using GalactiLog.Api.Mcp.Tools;

namespace GalactiLog.Api.Mcp;

/// <summary>
/// Which tool classes the MCP endpoint offers, decided when the server starts. This list is the
/// whole mechanism: a class that is not returned here is not registered, so its tools are in no
/// <c>tools/list</c> answer and cannot be called.
/// </summary>
/// <remarks>
/// <para>
/// <b>Adding a read tool.</b> Write a static class in <c>Mcp/Tools</c> marked
/// <c>[McpServerToolType]</c>, give each tool a static method marked
/// <c>[McpServerTool(Name = "snake_case_name", ReadOnly = true)]</c> with a
/// <c>[Description]</c>, and add the class to the first list below. A method takes its services
/// as parameters (<c>ITargetsApi</c>, <c>ILibraryApi</c>, <c>IScanApi</c>,
/// <c>CancellationToken</c>) and its arguments as the rest; it returns a V1 record, which is
/// written with <see cref="ApiJson.Options"/>, so a tool's fields are the REST route's fields.
/// It checks its arguments with <see cref="McpArgs"/>, keeps a list inside the page sizes of
/// <see cref="McpLimits"/> and returns it as a <see cref="McpPage{T}"/>, so the model is told
/// when there is more.
/// </para>
/// <para>
/// <b>Adding a write tool.</b> The same, in a class of its own that is added below only under
/// its setting, and whose every method takes an <see cref="Pipeline.ApiCallerAccessor"/> and
/// calls <c>RequireWrite()</c> before it does anything: the setting says the tool exists, the
/// key says this caller may use it.
/// </para>
/// <para>
/// A method that throws <see cref="ApiException"/>, its own or a service's, fails the tool call
/// with that exception's text. Anything else it throws reaches the client as a generic failure.
/// </para>
/// </remarks>
public static class McpToolCatalog
{
    public static IReadOnlyList<Type> ToolTypes(ApiServerOptions options)
    {
        // Read tools: always offered.
        List<Type> types =
        [
            typeof(TargetReadTools),
            typeof(LibraryReadTools),
            typeof(ScanReadTools),
        ];

        // Write tools: each behind its own setting, both off by default.
        if (options.McpAllowNotes)
        {
            types.Add(typeof(NotesWriteTools));
        }

        if (options.McpAllowScan)
        {
            types.Add(typeof(ScanWriteTools));
        }

        return types;
    }
}
