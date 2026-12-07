using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalactiLog.App.Services;
using GalactiLog.App.ViewModels.TargetDetail;
using GalactiLog.Core.Settings;
using GalactiLog.Data.Repositories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GalactiLog.App.ViewModels.Settings;

/// <summary>
/// One row of the External Tools tab's key list. Revoke and Delete are both two-press, the shape
/// <see cref="CustomColumnRowViewModel"/> uses: the first press arms the row and shows what will
/// happen, the second does it.
/// </summary>
public sealed partial class ApiKeyRowViewModel : ObservableObject
{
    private readonly ApiKeysViewModel _owner;

    internal ApiKeyRowViewModel(ApiKeysViewModel owner, ApiKeyInfo key, Func<DateTime, string> formatInstant)
    {
        _owner = owner;
        Id = key.Id;
        Name = key.Name;
        PrefixText = key.Prefix + "...";
        AccessText = key.CanWrite ? "Read and write" : "Read only";
        CreatedText = formatInstant(key.CreatedAt);
        LastUsedText = key.LastUsedAt is { } used ? formatInstant(used) : "Never";
        IsRevoked = key.IsRevoked;
        StateText = key.RevokedAt is { } revoked ? $"Revoked {formatInstant(revoked)}" : "Active";
    }

    public Guid Id { get; }

    public string Name { get; }

    /// <summary>The first characters of the key, for telling keys apart. Never the key.</summary>
    public string PrefixText { get; }

    public string AccessText { get; }

    public string CreatedText { get; }

    public string LastUsedText { get; }

    public string StateText { get; }

    public bool IsRevoked { get; }

    /// <summary>A live key can be revoked; only a revoked one can be deleted.</summary>
    public bool CanRevoke => !IsRevoked;

    /// <summary>True between the first press of Revoke or Delete and the second, or Cancel. Only
    /// one row in the list is ever armed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial bool ConfirmPending { get; private set; }

    public string ConfirmMessage => IsRevoked
        ? "Delete this key from the list? This cannot be undone."
        : "Revoke this key? Anything using it stops working at once. This cannot be undone.";

    [RelayCommand]
    private void Arm() => _owner.Arm(this);

    [RelayCommand]
    private void CancelConfirm() => ConfirmPending = false;

    private bool CanConfirm() => ConfirmPending;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private Task ConfirmAsync()
        => CanConfirm() ? _owner.ConfirmAsync(this) : Task.CompletedTask;

    /// <summary>Called by the owning list only.</summary>
    internal void SetConfirmPending(bool value) => ConfirmPending = value;
}

/// <summary>
/// The External Tools tab's key list for the local API: list, create, revoke, delete.
/// </summary>
/// <remarks>
/// <para>
/// <b>Applied at once, never staged.</b> A key is a row in the catalogue, not a setting, so every
/// action here writes immediately and re-reads the list, the shape
/// <see cref="CustomColumnsTabViewModel"/> established for the other row-backed Settings list:
/// the write runs off the UI thread, a failure leaves the form as it was and says why, and the
/// rows are never patched in place.
/// </para>
/// <para>
/// <b>The raw key.</b> Creating a key returns it once. It is held in <see cref="CreatedKey"/>
/// until the user dismisses it, creates another, or leaves the tab (the view dismisses it), and
/// it exists nowhere else: it is never logged, never written to a setting, and the catalogue
/// stores only its digest, so nothing can show it again.
/// </para>
/// <para>
/// Every collaborator is a delegate, so the list constructs in a test with no database.
/// </para>
/// </remarks>
public sealed partial class ApiKeysViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<ApiKeyInfo>> _list;
    private readonly Func<string, bool, CreatedApiKey> _create;
    private readonly Func<Guid, bool> _revoke;
    private readonly Func<Guid, bool> _delete;
    private readonly Func<string, Task> _copyText;
    private readonly Func<GeneralSettings> _general;
    private readonly Action<Action> _post;
    private readonly ILogger _logger;

    // Only the newest load or write may publish.
    private int _generation;

    /// <param name="list">Normally <c>ApiKeyRepository.List</c>.</param>
    /// <param name="create">Normally <c>ApiKeyRepository.Create</c>.</param>
    /// <param name="revoke">Normally <c>ApiKeyRepository.Revoke</c>.</param>
    /// <param name="delete">Normally <c>ApiKeyRepository.Delete</c>.</param>
    /// <param name="copyText">Normally <c>ShellIntegration.CopyTextAsync</c>.</param>
    /// <param name="general">The general document, for the timezone and clock the dates are
    /// shown in. <c>AppHost</c> passes its memo.</param>
    public ApiKeysViewModel(
        Func<IReadOnlyList<ApiKeyInfo>> list,
        Func<string, bool, CreatedApiKey> create,
        Func<Guid, bool> revoke,
        Func<Guid, bool> delete,
        Func<string, Task> copyText,
        Func<GeneralSettings>? general = null,
        Action<Action>? post = null,
        ILogger? logger = null)
    {
        _list = list;
        _create = create;
        _revoke = revoke;
        _delete = delete;
        _copyText = copyText;
        _general = general ?? (() => new GeneralSettings());
        _post = post ?? UiPost.Default;
        _logger = logger ?? NullLogger.Instance;

        NewKeyName = "";
    }

    public ObservableCollection<ApiKeyRowViewModel> Rows { get; } = [];

    /// <summary>True once a load has shown there are no keys, which is when the list is replaced
    /// by one line saying so.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    public partial string NewKeyName { get; set; }

    /// <summary>Whether the key being created may change anything. Off by default: a key that
    /// can only read is the safe one to hand out.</summary>
    [ObservableProperty]
    public partial bool NewKeyCanWrite { get; set; }

    /// <summary>The key just created, in full. Null except between a create and its dismissal.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCreatedKey))]
    [NotifyCanExecuteChangedFor(nameof(CopyCreatedKeyCommand))]
    public partial string? CreatedKey { get; private set; }

    /// <summary>The name the key above was created under, for the line that introduces it.</summary>
    [ObservableProperty]
    public partial string? CreatedKeyName { get; private set; }

    public bool HasCreatedKey => CreatedKey is not null;

    /// <summary>True once Copy has put the key above on the clipboard.</summary>
    [ObservableProperty]
    public partial bool CreatedKeyCopied { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrorMessage))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasErrorMessage => ErrorMessage is not null;

    /// <summary>The in-flight load or write, so a test awaits it instead of sleeping.</summary>
    internal Task PendingWork { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Reads the list. Called by the owning view each time the tab is shown, so "last used" is as
    /// fresh as the visit, and never from this constructor.
    /// </summary>
    public Task RefreshAsync()
    {
        var generation = ++_generation;
        var task = Task.Run(() =>
        {
            try
            {
                var keys = _list();
                _post(() => Publish(generation, keys, null, null));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Loading the local API keys failed");
                _post(() => Publish(generation, null, "The keys could not be read. See the log for details.", null));
            }
        });
        PendingWork = task;
        return task;
    }

    private bool CanCreate() => !IsBusy && NewKeyName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync()
    {
        if (!CanCreate())
        {
            return Task.CompletedTask;
        }

        var name = NewKeyName.Trim();
        if (name.Length > ApiKeyRepository.MaxNameLength)
        {
            ErrorMessage = $"A key name can be up to {ApiKeyRepository.MaxNameLength} characters.";
            return Task.CompletedTask;
        }

        var canWrite = NewKeyCanWrite;
        return RunWrite(
            () =>
            {
                var created = _create(name, canWrite);
                return () =>
                {
                    CreatedKey = created.RawKey;
                    CreatedKeyName = created.Key.Name;
                    CreatedKeyCopied = false;
                    NewKeyName = "";
                    NewKeyCanWrite = false;
                };
            },
            "The key could not be created. See the log for details.");
    }

    private bool CanCopyCreatedKey() => CreatedKey is not null;

    [RelayCommand(CanExecute = nameof(CanCopyCreatedKey))]
    private async Task CopyCreatedKeyAsync()
    {
        if (CreatedKey is not { } key)
        {
            return;
        }

        try
        {
            await _copyText(key);
            CreatedKeyCopied = true;
        }
        catch (Exception ex)
        {
            // The exception, never the text that was being copied.
            _logger.LogWarning(ex, "Copying a new local API key to the clipboard failed");
            ErrorMessage = "The key could not be copied. Select it and copy it by hand.";
        }
    }

    /// <summary>Forgets the key shown after a create. Nothing can show it again.</summary>
    [RelayCommand]
    private void DismissCreatedKey()
    {
        CreatedKey = null;
        CreatedKeyName = null;
        CreatedKeyCopied = false;
    }

    /// <summary>Disarms every other row and arms <paramref name="row"/>, so two rows are never
    /// armed at once.</summary>
    internal void Arm(ApiKeyRowViewModel row)
    {
        foreach (var other in Rows)
        {
            if (!ReferenceEquals(other, row))
            {
                other.SetConfirmPending(false);
            }
        }

        row.SetConfirmPending(true);
    }

    /// <summary>The second press: revokes a live key, deletes a revoked one.</summary>
    internal Task ConfirmAsync(ApiKeyRowViewModel row)
    {
        var id = row.Id;
        return row.IsRevoked
            ? RunWrite(
                () =>
                {
                    _delete(id);
                    return null;
                },
                "The key could not be deleted. See the log for details.")
            : RunWrite(
                () =>
                {
                    _revoke(id);
                    return null;
                },
                "The key could not be revoked. See the log for details.");
    }

    // The one path every write here takes: run it off the UI thread, re-read the list whether or
    // not it succeeded (a key another window revoked meanwhile should show as it is), and publish
    // both through one post. The write returns what to do to the form once it has landed.
    private Task RunWrite(Func<Action?> write, string failureMessage)
    {
        IsBusy = true;
        var generation = ++_generation;
        var task = Task.Run(() =>
        {
            Action? afterSuccess = null;
            string? error = null;
            try
            {
                afterSuccess = write();
            }
            catch (ArgumentException ex)
            {
                // The repository's own refusal of a name. Its message is the sentence to show.
                error = ex.Message;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "A local API key change failed");
                error = failureMessage;
            }

            IReadOnlyList<ApiKeyInfo>? keys = null;
            try
            {
                keys = _list();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Loading the local API keys failed");
                error ??= "The keys could not be read. See the log for details.";
            }

            _post(() => Publish(generation, keys, error, afterSuccess));
        });
        PendingWork = task;
        return task;
    }

    private void Publish(int generation, IReadOnlyList<ApiKeyInfo>? keys, string? error, Action? afterSuccess)
    {
        // A newer load or write has been issued, so this answer is stale. What a create returned
        // is still shown: the key exists, and this is the only chance to see it.
        if (generation != _generation)
        {
            afterSuccess?.Invoke();
            return;
        }

        IsBusy = false;
        ErrorMessage = error;
        afterSuccess?.Invoke();
        if (keys is null)
        {
            return;
        }

        var general = _general();
        var zone = SessionTimeFormat.Resolve(general.DisplayTimezoneId);
        string Format(DateTime utc)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
            return $"{MetricText.Date(DateOnly.FromDateTime(local))} {SessionTimeFormat.Format(utc, zone, general.Use24HTime)}";
        }

        Rows.Clear();
        foreach (var key in keys)
        {
            Rows.Add(new ApiKeyRowViewModel(this, key, Format));
        }

        IsEmpty = Rows.Count == 0;
    }
}
