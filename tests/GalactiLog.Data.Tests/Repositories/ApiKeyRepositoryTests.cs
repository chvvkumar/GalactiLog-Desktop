using System.Text.RegularExpressions;
using GalactiLog.Data.Repositories;
using Xunit;

namespace GalactiLog.Data.Tests.Repositories;

// The local API's bearer keys. A failure in this class is either a credential that outlives its
// revocation, a raw key that reached the database, or a read-only request that turned into a
// write on every call.
public class ApiKeyRepositoryTests : IDisposable
{
    private readonly TestDatabaseHandle _db = TestDatabaseFactory.CreateMigratedDatabase();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 4, 20, 0, 0, TimeSpan.Zero));

    public void Dispose() => _db.Dispose();

    private ApiKeyRepository Make() => new(_db.ConnectionString, _time);

    private GalactiLogContext OpenRead() => new(GalactiLogContextOptions.Create(_db.ConnectionString));

    [Fact]
    public void Create_ReturnsARawKeyInTheWebApplicationsShape()
    {
        var created = Make().Create("  Claude Code  ", canWrite: true);

        Assert.Matches(new Regex("^glg_[0-9a-f]{40}$"), created.RawKey);
        Assert.Equal("Claude Code", created.Key.Name);
        Assert.True(created.Key.CanWrite);
        Assert.Equal(created.RawKey[..12], created.Key.Prefix);
        Assert.Equal(_time.GetUtcNow().UtcDateTime, created.Key.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, created.Key.CreatedAt.Kind);
        Assert.Null(created.Key.LastUsedAt);
        Assert.False(created.Key.IsRevoked);
    }

    [Fact]
    public void Create_StoresOnlyTheDigest()
    {
        var created = Make().Create("laptop", canWrite: false);

        using var context = OpenRead();
        var row = context.ApiKeys.Single();
        Assert.Equal(ApiKeyRepository.Hash(created.RawKey), row.KeyHash);
        Assert.Matches(new Regex("^[0-9a-f]{64}$"), row.KeyHash);

        // The raw key appears in no column: the prefix is its first 12 characters and nothing more.
        Assert.DoesNotContain(created.RawKey, row.KeyHash + "|" + row.Prefix + "|" + row.Name, StringComparison.Ordinal);
        Assert.Equal(12, row.Prefix.Length);
    }

    [Fact]
    public void Create_TwoKeys_AreDifferent()
    {
        var repository = Make();

        Assert.NotEqual(repository.Create("a", false).RawKey, repository.Create("b", false).RawKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_ABlankName_Throws(string name)
    {
        Assert.Throws<ArgumentException>(() => Make().Create(name, canWrite: false));
        Assert.Empty(Make().List());
    }

    [Fact]
    public void Create_ANameOverTheLimit_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => Make().Create(new string('x', ApiKeyRepository.MaxNameLength + 1), canWrite: false));
    }

    [Fact]
    public void List_ReturnsEveryKeyOldestFirst_RevokedIncluded()
    {
        var repository = Make();
        var first = repository.Create("first", false);
        _time.Advance(TimeSpan.FromMinutes(1));
        var second = repository.Create("second", true);
        repository.Revoke(first.Key.Id);

        var keys = repository.List();

        Assert.Equal(new[] { first.Key.Id, second.Key.Id }, keys.Select(k => k.Id));
        Assert.True(keys[0].IsRevoked);
        Assert.False(keys[1].IsRevoked);
    }

    [Fact]
    public void Verify_ALiveKey_ReturnsIt()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: true);

        var verified = repository.Verify(created.RawKey);

        Assert.NotNull(verified);
        Assert.Equal(created.Key.Id, verified.Id);
        Assert.True(verified.CanWrite);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("glg_0000000000000000000000000000000000000000")]
    [InlineData("not a key")]
    public void Verify_AnUnknownKey_ReturnsNull(string? raw)
    {
        Make().Create("laptop", canWrite: false);

        Assert.Null(Make().Verify(raw));
    }

    [Fact]
    public void Verify_IsCaseSensitive()
    {
        var created = Make().Create("laptop", canWrite: false);

        Assert.Null(Make().Verify(created.RawKey.ToUpperInvariant()));
    }

    [Fact]
    public void Verify_ARevokedKey_ReturnsNull()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: false);
        Assert.True(repository.Revoke(created.Key.Id));

        Assert.Null(repository.Verify(created.RawKey));
    }

    [Fact]
    public void Verify_WritesLastUsedAt_AtMostOncePerResolution()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: false);

        _time.Advance(TimeSpan.FromSeconds(5));
        var firstUse = _time.GetUtcNow().UtcDateTime;
        Assert.Equal(firstUse, repository.Verify(created.RawKey)!.LastUsedAt);

        // Inside the window: verified, and the stored instant does not move.
        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(firstUse, repository.Verify(created.RawKey)!.LastUsedAt);
        Assert.Equal(firstUse, repository.List().Single().LastUsedAt);

        // At the window's edge it moves.
        _time.Advance(TimeSpan.FromSeconds(1));
        var secondUse = _time.GetUtcNow().UtcDateTime;
        Assert.Equal(secondUse, repository.Verify(created.RawKey)!.LastUsedAt);
        Assert.Equal(secondUse, repository.List().Single().LastUsedAt);
    }

    [Fact]
    public void Revoke_AnUnknownId_ReturnsFalse()
        => Assert.False(Make().Revoke(Guid.NewGuid()));

    [Fact]
    public void Revoke_Twice_KeepsTheFirstInstant()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: false);
        repository.Revoke(created.Key.Id);
        var revokedAt = repository.List().Single().RevokedAt;

        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(repository.Revoke(created.Key.Id));

        Assert.Equal(revokedAt, repository.List().Single().RevokedAt);
    }

    [Fact]
    public void Delete_ALiveKey_Throws_AndKeepsIt()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: false);

        Assert.Throws<InvalidOperationException>(() => repository.Delete(created.Key.Id));

        Assert.NotNull(repository.Verify(created.RawKey));
    }

    [Fact]
    public void Delete_ARevokedKey_RemovesTheRow()
    {
        var repository = Make();
        var created = repository.Create("laptop", canWrite: false);
        repository.Revoke(created.Key.Id);

        Assert.True(repository.Delete(created.Key.Id));

        Assert.Empty(repository.List());
        Assert.Null(repository.Verify(created.RawKey));
    }

    [Fact]
    public void Delete_AnUnknownId_ReturnsFalse()
        => Assert.False(Make().Delete(Guid.NewGuid()));

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
