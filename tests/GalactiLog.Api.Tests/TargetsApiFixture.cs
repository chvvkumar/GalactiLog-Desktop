using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Ports;
using GalactiLog.Api.Tests.TestSupport;
using GalactiLog.Core.Settings;
using GalactiLog.Data;
using GalactiLog.Data.Entities;
using GalactiLog.Data.Repositories;
using GalactiLog.Data.Tests;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GalactiLog.Api.Tests;

// The real server over a real, migrated SQLite database holding a small library written by hand,
// so every figure a targets test asserts can be worked out from the rows below. Only the key
// store and the thumbnail cache are faked: the targets service, its queries and the JSON are the
// ones the application runs.
//
// The library:
//   M 31      six LIGHT frames over two nights and two rigs, one of them with no capture time
//   NGC 7000  one LIGHT frame
//   Sh2-129   four LIGHT frames, no equipment recorded
//   Empty Field   a target with no frame at all
//   Merged Away   merged into M 31, with a frame still pointing at it
//   "Mystery Blob"  two LIGHT frames whose OBJECT resolved to nothing
//   and four calibration frames.
internal sealed class TargetsApiFixture : IAsyncDisposable
{
    public static readonly DateOnly FirstNight = new(2026, 3, 1);
    public static readonly DateOnly SecondNight = new(2026, 3, 5);

    private readonly TestDatabaseHandle _db;
    private readonly ApiServer _server;

    private TargetsApiFixture(TestDatabaseHandle db, ApiServer server, SettingsStore settings, FakeThumbnails thumbnails)
    {
        _db = db;
        _server = server;
        Settings = settings;
        Thumbnails = thumbnails;
        Client = new HttpClient { BaseAddress = new Uri(server.Status.Endpoints[0]) };
    }

    public string ConnectionString => _db.ConnectionString;
    public SettingsStore Settings { get; }
    public FakeThumbnails Thumbnails { get; }
    public HttpClient Client { get; }

    public Target M31 { get; private set; } = null!;
    public Target Ngc7000 { get; private set; } = null!;
    public Target Sh2129 { get; private set; } = null!;
    public Target EmptyField { get; private set; } = null!;
    public Target MergedAway { get; private set; } = null!;

    /// <summary>M 31's frames in the order the frames route lists them.</summary>
    public IReadOnlyList<Image> M31Frames { get; private set; } = [];

    public static async Task<TargetsApiFixture> StartAsync(bool seed = true)
    {
        var db = TestDatabaseFactory.CreateMigratedDatabase();
        var settings = new SettingsStore(new SettingsRepository(db.ConnectionString));
        var thumbnails = new FakeThumbnails();
        var server = new ApiServer(
            new ApiHostServices
            {
                Database = new DatabaseConnectionString(db.ConnectionString),
                Settings = settings,
                Thumbnails = thumbnails,
            },
            new CapturingLoggerFactory(),
            services => services.AddSingleton<IApiKeyVerifier>(new FakeKeys()));

        var status = await server.StartAsync(new ApiServerOptions { Enabled = true, Port = 0 });
        if (!status.IsListening)
        {
            db.Dispose();
            throw new InvalidOperationException($"The test server did not start: {status.Message}");
        }

        var fixture = new TargetsApiFixture(db, server, settings, thumbnails);
        if (seed)
        {
            fixture.Seed();
        }

        return fixture;
    }

    public Task<HttpResponseMessage> GetAsync(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", ApiTestHost.ReadKey);
        return Client.SendAsync(request);
    }

    /// <summary>The body of a 200, with its text for the cases that assert what is not in it.</summary>
    public async Task<(JsonElement Json, string Text)> JsonAsync(string path)
    {
        var response = await GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {(int)response.StatusCode}: {text}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(text);
        return (document.RootElement.Clone(), text);
    }

    public async Task AssertNotFoundAsync(string path, string detail)
    {
        var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(detail, await ApiTestHost.DetailAsync(response));
    }

    public Image AddFrame(Target? target, DateOnly night, Action<Image>? configure = null)
        => LibrarySeeder.AddFrame(ConnectionString, target?.Id, night, configure);

    private void Seed()
    {
        // "H-alpha" and "RC8 f/8" are stored spellings the alias map folds; the settings hook
        // tells the server's own alias cache they changed.
        Settings.SaveFilters(new Dictionary<string, FilterSetting>
        {
            ["Ha"] = new() { Aliases = ["H-alpha"] },
            ["OIII"] = new(),
            ["L"] = new(),
        });
        Settings.SaveEquipment(new EquipmentSettings
        {
            Telescopes = new() { ["RC8"] = new() { Aliases = ["RC8 f/8"] } },
        });
        Settings.MutateGeneral(general => general with
        {
            AstroBinBortle = 4,
            AstroBinFilterIdsDocument = JsonDocument.Parse("""{"Ha": 4657, "L": 4660}""").RootElement.Clone(),
        });

        M31 = LibrarySeeder.AddTarget(ConnectionString, "M 31", target =>
        {
            target.CatalogId = "M 31";
            target.CommonName = "Andromeda Galaxy";
            target.Aliases = """["NGC 224","Andromeda"]""";
            target.Ra = 10.6847;
            target.Dec = 41.269;
            target.ObjectType = "G";
            target.Constellation = "And";
            target.SizeMajor = 190;
            target.SizeMinor = 60;
            target.VMag = 3.44;
            target.SurfaceBrightness = 13.5;
            target.SacDescription = "vB,eL,vmE";
            target.SacNotes = "Andromeda Galaxy";
            target.Notes = "Needs more Ha.";
            target.ReferenceThumbnailPath = "reference/m31.jpg";
        });
        Ngc7000 = LibrarySeeder.AddTarget(ConnectionString, "NGC 7000", target => target.CommonName = "North America Nebula");
        Sh2129 = LibrarySeeder.AddTarget(ConnectionString, "Sh2-129");
        EmptyField = LibrarySeeder.AddTarget(ConnectionString, "Empty Field");
        MergedAway = LibrarySeeder.AddTarget(ConnectionString, "Merged Away", target =>
        {
            target.MergedIntoId = M31.Id;
            target.MergedAt = new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        });

        var first = FirstNight.ToDateTime(new TimeOnly(20, 0));
        var second = SecondNight.ToDateTime(new TimeOnly(21, 0));
        M31Frames =
        [
            AddFrame(M31, FirstNight, frame =>
            {
                Rc8(frame);
                frame.CaptureDate = first;
                frame.FilterUsed = "H-alpha";
                frame.ExposureTime = 300;
                frame.MedianHfr = 2.0;
                frame.ArcsecPerPixel = 1.5;
                frame.Eccentricity = 0.30;
                frame.EccentricitySource = "header";
                frame.Fwhm = 3.0;
                frame.DetectedStars = 100;
                frame.GuidingRmsArcsec = 0.5;
                frame.CameraGain = 100;
                frame.SensorTemp = -10;
                frame.Airmass = 1.1;
                frame.AmbientTemp = 5;
                frame.Humidity = 50;
                frame.CloudCover = 10;
                frame.SkyQuality = 21.2;
                frame.ThumbnailPath = "thumbs/m31-old.jpg";
                frame.RawHeaders = """{"OBJECT":"M 31","OFFSET":30,"SECRET":"header"}""";
            }),
            AddFrame(M31, FirstNight, frame =>
            {
                Rc8(frame);
                frame.CaptureDate = first.AddMinutes(10).AddMilliseconds(500);
                frame.FilterUsed = "Ha";
                frame.ExposureTime = 300;
                frame.MedianHfr = 3.0;
                frame.ArcsecPerPixel = 1.5;
                frame.Eccentricity = 0.40;
                frame.EccentricitySource = "header";
                frame.Fwhm = 4.0;
                frame.DetectedStars = 200;
                frame.GuidingRmsArcsec = 0.7;
                frame.CameraGain = 100;
                frame.SensorTemp = -9.5;
                frame.Airmass = 1.3;
                frame.AmbientTemp = 4;
                frame.Humidity = 60;
                frame.CloudCover = 20;
                frame.SkyQuality = 21.4;
            }),
            AddFrame(M31, FirstNight, frame =>
            {
                Rc8(frame);
                frame.CaptureDate = first.AddMinutes(20);
                frame.FilterUsed = "OIII";
                frame.ExposureTime = 120;
                frame.MedianHfr = 4.0;
                frame.CameraGain = 120;
            }),
            AddFrame(M31, SecondNight, frame =>
            {
                Fra600(frame);
                frame.CaptureDate = second;
                frame.FilterUsed = "L";
                frame.ExposureTime = 60;
            }),
            AddFrame(M31, SecondNight, frame =>
            {
                Fra600(frame);
                frame.CaptureDate = second.AddMinutes(5);
                frame.FilterUsed = "L";
                frame.ExposureTime = 60;
                frame.RotatorPosition = 123.5;
                frame.ThumbnailPath = "thumbs/m31-new.jpg";
            }),
            AddFrame(M31, SecondNight, frame =>
            {
                Fra600(frame);
                frame.CaptureDate = null;
                frame.FilterUsed = "L";
                frame.ExposureTime = 60;
                frame.ThumbnailPath = "thumbs/m31-undated.jpg";
            }),
        ];

        // A calibration frame of the target is no frame of it anywhere in this area.
        AddFrame(M31, FirstNight, frame =>
        {
            frame.ImageType = "DARK";
            frame.Camera = "ASI2600MM";
        });

        AddFrame(Ngc7000, new DateOnly(2026, 2, 1), frame =>
        {
            Fra600(frame);
            frame.FilterUsed = "L";
        });

        for (var index = 0; index < 4; index++)
        {
            AddFrame(Sh2129, new DateOnly(2026, 4, 1), frame => frame.CaptureDate = frame.CaptureDate!.Value.AddMinutes(index));
        }

        AddFrame(MergedAway, FirstNight);
        for (var index = 0; index < 2; index++)
        {
            AddFrame(null, FirstNight, frame => frame.RawHeaders = LibrarySeeder.RawHeadersWithObject("Mystery Blob"));
        }

        Calibration("DARK", "ASI2600MM");
        Calibration("FLAT", "ASI2600MM");
        Calibration("BIAS", "Some Other Camera");
    }

    private void Calibration(string type, string camera)
        => AddFrame(null, FirstNight, frame =>
        {
            frame.ImageType = type;
            frame.Camera = camera;
        });

    private static void Rc8(Image frame)
    {
        frame.Telescope = "RC8 f/8";
        frame.Camera = "ASI2600MM";
    }

    private static void Fra600(Image frame)
    {
        frame.Telescope = "FRA600";
        frame.Camera = "ASI294MC";
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _server.DisposeAsync();
        _db.Dispose();
    }
}

// The thumbnail cache as a dictionary: a stored path the test did not add has no bytes, which is
// what the real cache answers for a file that is gone.
internal sealed class FakeThumbnails : IThumbnailSource
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public ConcurrentQueue<string> Asked { get; } = new();

    public void Add(string storedPath, params byte[] bytes) => _files[storedPath] = bytes;

    public byte[]? ReadBytes(string storedPath)
    {
        Asked.Enqueue(storedPath);
        return _files.TryGetValue(storedPath, out var bytes) ? bytes : null;
    }
}
