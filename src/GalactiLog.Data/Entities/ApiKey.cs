using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace GalactiLog.Data.Entities;

/// <summary>A bearer credential for the local API and its MCP endpoint. Only the SHA-256 hex
/// digest of the raw key is stored; the raw value is shown once at creation and cannot be
/// recovered afterwards. <see cref="Prefix"/> holds the first 12 characters so a key can be told
/// apart in a list without keeping anything that authenticates.
/// <para>
/// Revoking sets <see cref="RevokedAt"/> rather than deleting the row, so a revoked key stays
/// visible with its last use; only a revoked key can then be deleted.
/// </para></summary>
[Table("api_keys")]
public class ApiKey
{
    [Column("id")] public Guid Id { get; set; }
    [Column("name")] public string Name { get; set; } = "";
    [Column("key_hash")] public string KeyHash { get; set; } = "";
    [Column("prefix")] public string Prefix { get; set; } = "";
    [Column("can_write")] public bool CanWrite { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; }
    [Column("last_used_at")] public DateTime? LastUsedAt { get; set; }
    [Column("revoked_at")] public DateTime? RevokedAt { get; set; }
}
