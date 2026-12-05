using System.ComponentModel;
using GalactiLog.Api.Pipeline;
using GalactiLog.Api.Services;
using ModelContextProtocol.Server;

namespace GalactiLog.Api.Mcp.Tools;

// Registered only while general.api_mcp_allow_notes is on.
//
// One tool for both kinds of note, not two. The target's notes and a night's notes are the same
// act on the same thing, the user's own text, and the setting that offers it is one switch; two
// tools would be two near-identical descriptions for a model to tell apart. What one tool risks
// is a model that forgets the night and overwrites the target's notes instead, so the answer says
// which note was replaced.
[McpServerToolType]
public static class NotesWriteTools
{
    [McpServerTool(Name = "update_notes", Title = "Update notes", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Replaces the user's notes on a target, or on one night of that target when session_date " +
        "is given. The new text replaces the old text entirely and the old text cannot be " +
        "recovered, so to add to a note read it first (get_target for the target's notes, " +
        "get_session for a night's) and send the whole new text. An empty text removes the " +
        "note. The answer's scope says which note was replaced: target or session. Needs an API " +
        "key with write access.")]
    public static async Task<McpNotesUpdated> UpdateNotes(
        ApiCallerAccessor caller,
        INotesApi notesApi,
        [Description("The target's id: a UUID from search_targets or list_targets, not the target's name.")] string target_id,
        [Description("The full new text of the note. Empty removes the note.")] string notes,
        [Description(
            "The night, written YYYY-MM-DD, to replace that night's notes for this target. Omit " +
            "to replace the target's own notes.")] string? session_date = null,
        CancellationToken ct = default)
    {
        caller.RequireWrite();
        var id = McpArgs.TargetId(target_id);
        DateOnly? night = string.IsNullOrEmpty(session_date) ? null : McpArgs.Night(session_date, "session_date");
        if (night is { } date)
        {
            await notesApi.UpdateSessionNotesAsync(id, date, notes, ct);
        }
        else
        {
            await notesApi.UpdateTargetNotesAsync(id, notes, ct);
        }

        return new McpNotesUpdated
        {
            Scope = night is null ? "target" : "session",
            TargetId = id.ToString(),
            SessionDate = night?.ToString("yyyy-MM-dd"),
            Cleared = string.IsNullOrEmpty(notes),
        };
    }
}
