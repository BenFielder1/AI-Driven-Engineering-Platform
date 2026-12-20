using System.Reflection;
using System.Text.RegularExpressions;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// FR-434 (1.0.0): one error-code table. The engine's codes are declared once, in <see cref="EngineErrorCodes"/>, and
/// <see cref="ErrorCodes"/> re-exports them under the same names. Constants are inlined at compile time, so reflection can
/// check the names and values but not where a value was spelled: the source checks do that.
/// </summary>
public sealed partial class Fr434ErrorCodeTableTests
{
    /// <summary>Project files and paths use Windows separators on this machine; the tests also run on Linux.</summary>
    private const char WindowsSeparator = (char)92;

    [Fact]
    public void FR434_every_engine_code_is_re_exported_under_the_same_name()
    {
        var host = Constants(typeof(ErrorCodes));
        var engine = Constants(typeof(EngineErrorCodes));

        // 34 at FR-434; FR-443 (1.0.0 PR 2) adds PROJECT_KIND_MISMATCH; FR-452 (PR 3) LIMIT_EXCEEDED and PACK_SLUG_TAKEN;
        // FR-466 PACK_INVALID; FR-462 IMPORT_INVALID; FR-456 TOOL_CALL_BLOCKED and TOOL_RESPONSE_TOO_LARGE; FR-455 SECRET_REQUIRED;
        // FR-510/FR-521 (PR 4) FORMULA_EVAL and FORMULA_LIMIT; FR-516 FETCH_NOT_FOUND and FETCH_UNAVAILABLE; FR-479/FR-481
        // (PR 6) VERSION_INVALID and VERSION_NOT_GREATER (moved from the host table) and PACK_VERSION_UNAVAILABLE; FR-486/FR-487
        // (M102) PACK_NOT_LISTED, ACCESS_BLOCKED and ACCESS_REVOKED; FR-490 (M103) APP_DISABLED (moved from the host table) and
        // INSUFFICIENT_SCOPE, which the pure §4.111 decision returns; FR-492 (M103 part b) IDEMPOTENCY_CONFLICT and QUOTA_EXCEEDED,
        // and FR-497 CREDENTIAL_NOT_OWNER (moved from the host table), which the platform's run and binding rules return;
        // FR-610 (1.1.0, M126) MODEL_UNAVAILABLE; FR-618 (M129) RENDER_FAILED.
        Assert.Equal(59, engine.Count);
        Assert.All(engine, e => Assert.Equal(e.Value, host.GetValueOrDefault(e.Key)));
    }

    [Fact]
    public void FR434_a_host_code_equal_to_an_engine_code_is_its_same_named_re_export()
    {
        var engine = Constants(typeof(EngineErrorCodes));

        var aliases = Constants(typeof(ErrorCodes))
            .Where(h => engine.Any(e => e.Value == h.Value && e.Key != h.Key))
            .Select(h => $"ErrorCodes.{h.Key} = \"{h.Value}\"")
            .ToList();

        Assert.Empty(aliases);
    }

    [Fact]
    public void FR434_the_host_table_declares_no_value_twice()
    {
        var duplicates = Constants(typeof(ErrorCodes))
            .GroupBy(c => c.Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(c => c.Key))}")
            .ToList();

        Assert.Empty(duplicates);
    }

    [Fact]
    public void FR434_ErrorCodes_RunAlreadyActive_is_the_engine_constant()
    {
        Assert.Equal(EngineErrorCodes.RunAlreadyActive, ErrorCodes.RunAlreadyActive);
        Assert.Contains(
            "public const string RunAlreadyActive = EngineErrorCodes.RunAlreadyActive;",
            File.ReadAllText(SourceFile("Tevrin.Domain", "Common", "ErrorCodes.cs")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void FR434_RUN_ALREADY_ACTIVE_is_spelled_once_in_backend_src()
    {
        var files = SourceFiles().Where(f => File.ReadAllText(f).Contains("\"RUN_ALREADY_ACTIVE\"", StringComparison.Ordinal)).ToList();

        Assert.Equal([SourceFile("Tevrin.Engine.Domain", "Common", "EngineErrorCodes.cs")], files);
    }

    [Fact]
    public void FR434_each_engine_code_is_declared_once_across_the_error_code_tables()
    {
        // Every *ErrorCodes.cs under backend/src (the host table, the engine's, the market data codes and any added later):
        // an engine code's literal declaration appears only in EngineErrorCodes.cs.
        var tables = SourceFiles().Where(f => Path.GetFileName(f).EndsWith("ErrorCodes.cs", StringComparison.Ordinal)).ToList();
        var declarations = tables
            .SelectMany(f => ConstDeclaration().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Value: m.Groups["value"].Value)))
            .ToList();

        var twice = Constants(typeof(EngineErrorCodes)).Values
            .Select(v => (Value: v, Files: declarations.Where(d => d.Value == v).Select(d => d.File).ToList()))
            .Where(x => x.Files.Count != 1 || x.Files[0] != "EngineErrorCodes.cs")
            .Select(x => $"{x.Value}: [{string.Join(", ", x.Files)}]")
            .ToList();

        Assert.Contains(tables, f => Path.GetFileName(f) == "ErrorCodes.cs");
        Assert.Empty(twice);
    }

    /// <summary>A literal string constant: <c>const string Name = "VALUE";</c>.</summary>
    [GeneratedRegex("""const\s+string\s+\w+\s*=\s*"(?<value>[A-Z0-9_]+)"\s*;""")]
    private static partial Regex ConstDeclaration();

    /// <summary>The public literal string constants declared directly on <paramref name="type"/> (not nested types, so
    /// <see cref="ErrorCodes.Guardian"/> stays separate).</summary>
    private static Dictionary<string, string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);

    /// <summary>The C# sources under backend/src, without build output.</summary>
    private static IEnumerable<string> SourceFiles()
    {
        var root = SourceRoot();
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path =>
            {
                var relative = Path.GetRelativePath(root, path).Replace(WindowsSeparator, '/');
                return !relative.Contains("/obj/", StringComparison.Ordinal) && !relative.Contains("/bin/", StringComparison.Ordinal);
            })
            .Select(Path.GetFullPath)
            .Order(StringComparer.Ordinal);
    }

    private static string SourceFile(params string[] parts) => Path.GetFullPath(Path.Combine([SourceRoot(), .. parts]));

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Tevrin.Domain", "Common", "ErrorCodes.cs");
            if (File.Exists(candidate))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
