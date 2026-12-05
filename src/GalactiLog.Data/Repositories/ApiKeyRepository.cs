using System.Security.Cryptography;
using System.Text;
using GalactiLog.Data.Entities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GalactiLog.Data.Repositories;

/// <summary>One stored key as a caller may see it: everything but the digest.</summary>
/// <param name="Prefix">The first 12 characters of the raw key, for telling keys apart.</param>
/// <param name="CreatedAt">UTC.</param>
/// <param name="LastUsedAt">UTC, at a resolution of
/// <see cref="ApiKeyRepository.LastUsedResolution"/>; null for a key never used.</param>
/// <param name="RevokedAt">UTC; null while the key is live.</param>
public sealed record ApiKeyInfo(
    Guid Id, string Name, string Prefix, bool CanWrite,
    DateTime CreatedAt, DateTime? LastUsedAt, DateTime? RevokedAt)
{
    public bool IsRevoked => RevokedAt is not null;
}

/// <summary>What <see cref="ApiKeyRepository.Create"/> returns. <paramref name="RawKey"/> is the
/// only copy of the key there will ever be.</summary>
public sealed record CreatedApiKey(ApiKeyInfo Key, string RawKey);

// The local API's bearer keys. A raw key is "glg_" plus 40 lowercase hex characters, the same
// shape the web application issues; only its SHA-256 hex digest is stored, so a copied database
// yields no usable credential and a lost key can only be replaced.
//
// Each call opens its own short-lived context, like every other repository here. Verify is the
// one call made on a request thread of the API server, so it is the one written to stay off the
// write lock: it reads without tracking and writes last_used_at at most once per
// LastUsedResolution.
public sealed class ApiKeyRepository(string connectionString, TimeProvider? timeProvider = null)
{
    public const string KeyPrefix = "glg_";
    public const int PrefixLength = 12;
    public const int MaxNameLength = 100;

    /// <summary>How stale <c>last_used_at</c> may get. Writing it on every request would turn each
    /// read-only API call into a write.</summary>
    public static readonly TimeSpan LastUsedResolution = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>Creates a key and returns it with its raw value.</summary>
    /// <exception cref="ArgumentException">The name is blank or longer than
    /// <see cref="MaxNameLength"/> once trimmed.</exception>
    public CreatedApiKey Create(string name, bool canWrite)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length is 0 or > MaxNameLength)
        {
            throw new ArgumentException($"A key name must be 1 to {MaxNameLength} characters.", nameof(name));
        }

        var raw = KeyPrefix + RandomNumberGenerator.GetHexString(40, lowercase: true);
        var key = new ApiKey
        {
            Id = Guid.NewGuid(),
            Name = trimmed,
            KeyHash = Hash(raw),
            Prefix = raw[..PrefixLength],
            CanWrite = canWrite,
            CreatedAt = Now(),
        };

        using var context = Open();
        context.ApiKeys.Add(key);
        context.SaveChanges();
        return new CreatedApiKey(ToInfo(key), raw);
    }

    /// <summary>Every key, revoked ones included, oldest first.</summary>
    public IReadOnlyList<ApiKeyInfo> List()
    {
        using var context = OpenRead();
        return [.. context.ApiKeys.OrderBy(k => k.CreatedAt).ThenBy(k => k.Id).AsEnumerable().Select(ToInfo)];
    }

    /// <summary>Marks a key revoked. False when there is no such key. A key already revoked keeps
    /// its original <c>revoked_at</c>.</summary>
    public bool Revoke(Guid id)
    {
        using var context = Open();
        var key = context.ApiKeys.SingleOrDefault(k => k.Id == id);
        if (key is null)
        {
            return false;
        }

        if (key.RevokedAt is null)
        {
            key.RevokedAt = Now();
            context.SaveChanges();
        }

        return true;
    }

    /// <summary>Deletes a revoked key's row. False when there is no such key.</summary>
    /// <exception cref="InvalidOperationException">The key is not revoked: revoking first is the
    /// only way to a permanent delete.</exception>
    public bool Delete(Guid id)
    {
        using var context = Open();
        var key = context.ApiKeys.SingleOrDefault(k => k.Id == id);
        if (key is null)
        {
            return false;
        }

        if (key.RevokedAt is null)
        {
            throw new InvalidOperationException("Revoke the key first.");
        }

        context.ApiKeys.Remove(key);
        context.SaveChanges();
        return true;
    }

    /// <summary>The live key a raw value belongs to, or null when it is unknown or revoked.
    /// Records the use in <c>last_used_at</c> at most once per <see cref="LastUsedResolution"/>;
    /// a database too busy to take that write still verifies the key.</summary>
    public ApiKeyInfo? Verify(string? rawKey)
    {
        if (string.IsNullOrEmpty(rawKey))
        {
            return null;
        }

        var hash = Hash(rawKey);
        ApiKey? key;
        using (var context = OpenRead())
        {
            key = context.ApiKeys.SingleOrDefault(k => k.KeyHash == hash);
        }

        if (key is null || key.RevokedAt is not null)
        {
            return null;
        }

        var now = Now();
        if (key.LastUsedAt is null || now - key.LastUsedAt.Value >= LastUsedResolution)
        {
            try
            {
                using var context = Open();
                context.ApiKeys
                    .Where(k => k.Id == key.Id)
                    .ExecuteUpdate(setters => setters.SetProperty(k => k.LastUsedAt, now));
                key.LastUsedAt = now;
            }
            catch (SqliteException)
            {
                // A scan holding the write lock past the busy timeout. The column is a convenience
                // for the key list; the next request after the scan writes it.
            }
        }

        return ToInfo(key);
    }

    /// <summary>The stored form of a raw key: lowercase SHA-256 hex of its UTF-8 bytes.</summary>
    public static string Hash(string rawKey)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey)));

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private static ApiKeyInfo ToInfo(ApiKey key) => new(
        key.Id, key.Name, key.Prefix, key.CanWrite,
        DateTime.SpecifyKind(key.CreatedAt, DateTimeKind.Utc),
        key.LastUsedAt is { } used ? DateTime.SpecifyKind(used, DateTimeKind.Utc) : null,
        key.RevokedAt is { } revoked ? DateTime.SpecifyKind(revoked, DateTimeKind.Utc) : null);

    private GalactiLogContext Open()
        => new(GalactiLogContextOptions.Create(connectionString, tracking: true));

    private GalactiLogContext OpenRead()
        => new(GalactiLogContextOptions.Create(connectionString));
}
