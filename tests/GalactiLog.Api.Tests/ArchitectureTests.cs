using System.Reflection;
using Xunit;

namespace GalactiLog.Api.Tests;

// GalactiLog.App references GalactiLog.Api, never the reverse: the server reaches the
// application through the ports in GalactiLog.Api.Ports and nothing else. The same shape as
// CoreHasNoUiOrEfReferenceTest in GalactiLog.Core.Tests.
public class ArchitectureTests
{
    [Fact]
    public void ApiAssembly_ReferencesNeitherTheAppNorAvalonia()
    {
        var referenced = typeof(ApiServer).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();

        Assert.Contains("GalactiLog.Core", referenced);
        Assert.Contains("GalactiLog.Data", referenced);
        Assert.DoesNotContain(referenced, name =>
            name is not null &&
            (name.StartsWith("Avalonia", StringComparison.Ordinal) ||
             name.Equals("GalactiLog", StringComparison.Ordinal) ||
             name.StartsWith("GalactiLog.App", StringComparison.Ordinal) ||
             name.StartsWith("GalactiLog.Cli", StringComparison.Ordinal)));
    }

    [Fact]
    public void ThePortInterfaces_NameNoTypeFromOutsideTheApiAndTheBaseLibrary()
    {
        // A port is what the App implements. One that took a Data or ASP.NET type in a signature
        // would drag that dependency into the App's implementation of it.
        var ports = typeof(ApiServer).Assembly.GetTypes()
            .Where(type => type is { IsInterface: true, Namespace: "GalactiLog.Api.Ports" })
            .ToList();
        Assert.Equal(3, ports.Count);

        foreach (var member in ports.SelectMany(port => port.GetMethods()))
        {
            var named = member.GetParameters().Select(parameter => parameter.ParameterType).Append(member.ReturnType);
            Assert.All(named, type => Assert.True(
                type.Assembly == typeof(ApiServer).Assembly || type.Assembly == typeof(object).Assembly,
                $"{member.DeclaringType!.Name}.{member.Name} names {type.FullName}"));
        }
    }
}
