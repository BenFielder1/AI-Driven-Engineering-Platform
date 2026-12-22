using Tevrin.Domain.Execution;

namespace Tevrin.Domain.Stack;

/// <summary>
/// FR-635, §4.137: the resources steps share without naming the same file: lockfiles, migrations, generated code and
/// registration files. A name is a kind (<c>lockfile</c>), a kind with its place (<c>lockfile (frontend/package-lock.json)</c>)
/// or any other text a plan uses. A kind without a place covers every place of that kind.
/// </summary>
public static class StackSharedResources
{
    public const string Lockfile = "lockfile";

    public const string Migrations = "migrations";

    public const string GeneratedCode = "generated code";

    public const string Registration = "registration";

    private static readonly string[] Kinds = [Lockfile, Migrations, GeneratedCode, Registration];

    /// <summary>What plans call the kinds, besides their own names.</summary>
    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lockfiles"] = Lockfile,
        ["lock file"] = Lockfile,
        ["lock files"] = Lockfile,
        ["migration"] = Migrations,
        ["database migration"] = Migrations,
        ["database migrations"] = Migrations,
        ["generated"] = GeneratedCode,
        ["generated client"] = GeneratedCode,
        ["generated files"] = GeneratedCode,
        ["generated folder"] = GeneratedCode,
        ["registrations"] = Registration,
        ["registration file"] = Registration,
        ["registration files"] = Registration,
        ["shared registration"] = Registration,
    };

    /// <summary>
    /// A step's effective shared resources: the <paramref name="declared"/> ones, then those the files it changes belong to in
    /// its <paramref name="stack"/> (<c>null</c> without one: only lockfiles are known).
    /// </summary>
    public static IReadOnlyList<string> Effective(StackResolution? stack, IReadOnlyList<string>? declared, IEnumerable<string> changedPaths)
    {
        ArgumentNullException.ThrowIfNull(changedPaths);
        var names = new List<string>();
        foreach (var name in (declared ?? []).Select(n => n.Trim()).Where(n => n.Length > 0))
        {
            // A plan may name the file itself ("frontend/package-lock.json").
            var places = OfPath(stack, name);
            names.AddRange(places.Count > 0 ? places : [Synonyms.GetValueOrDefault(name, name)]);
        }

        names.AddRange(changedPaths.SelectMany(p => OfPath(stack, p)));
        return [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The first resource both sets hold, with its place when either names one, or <c>null</c>.</summary>
    public static string? Common(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        foreach (var a in left)
        {
            foreach (var b in right)
            {
                if (Same(a, b))
                {
                    return a.Length >= b.Length ? a : b;
                }
            }
        }

        return null;
    }

    private static bool Same(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase)
        || Kinds.Any(kind => (IsKind(a, kind) && IsPlaceOf(b, kind)) || (IsKind(b, kind) && IsPlaceOf(a, kind)));

    private static bool IsKind(string name, string kind) => name.Equals(kind, StringComparison.OrdinalIgnoreCase);

    private static bool IsPlaceOf(string name, string kind) => name.StartsWith(kind + " (", StringComparison.OrdinalIgnoreCase);

    private static List<string> OfPath(StackResolution? stack, string changedPath)
    {
        var path = PathRules.Normalize(changedPath);
        var result = new List<string>();
        if (PathRules.IsLockfile(path))
        {
            result.Add(Place(Lockfile, path));
            return result;
        }

        if (stack is null)
        {
            return result;
        }

        if (stack.IsMigration(path))
        {
            // A composition has one data pack, so its migrations are one resource.
            result.Add(Migrations);
            return result;
        }

        // A changed manifest changes the lockfile the stack keeps beside it.
        if (path.Split('/')[^1] is "package.json" or "pyproject.toml")
        {
            result.AddRange(stack.GeneratedFiles.Select(g => g.Glob)
                .Where(g => PathRules.IsLockfile(g) && FolderOf(g).Equals(FolderOf(path), StringComparison.OrdinalIgnoreCase))
                .Select(g => Place(Lockfile, g)));
        }

        result.AddRange(stack.GeneratedFiles.Where(g => g.Matcher.IsMatch(path)).Select(g => Place(GeneratedCode, LiteralPart(g.Glob))));
        foreach (var pack in stack.Packs)
        {
            var globs = StackRegistrationFiles.Globs(pack.Id).Select(g => StackPlaceholders.ExpandGlob(g, stack.Paths)).OfType<string>();
            if (StackGlobSet.Of(globs).IsMatch(path))
            {
                result.Add(Place(Registration, pack.Id));
            }
        }

        return result;
    }

    private static string Place(string kind, string place) => $"{kind} ({place})";

    private static string FolderOf(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : string.Empty;

    /// <summary>The folder (or file) a glob starts with, before its first wildcard.</summary>
    private static string LiteralPart(string glob) => string.Join('/', glob.Split('/').TakeWhile(s => !s.Contains('*', StringComparison.Ordinal)));
}

/// <summary>
/// §4.137: the files in which a pack's skill has every feature register itself (routes, services, tables). Not a manifest
/// field, like <see cref="StackApiSurface"/>.
/// </summary>
public static class StackRegistrationFiles
{
    public static IReadOnlyList<string> Globs(string pack) => pack switch
    {
        "be-aspnet" => ["{be}/src/*Api*/Program.cs"],
        "be-express" => ["{be}/src/app.ts", "{be}/src/openapi/registry.ts"],
        "be-nestjs" => ["{be}/src/main.ts", "{be}/src/app.module.ts"],
        "be-fastapi" => ["{be}/app/main.py"],
        "fe-react-vite" => ["{fe}/src/App.tsx", "{fe}/src/main.tsx", "{fe}/src/router.tsx", "{fe}/src/routes.tsx"],
        "fe-vue" => ["{fe}/src/main.ts", "{fe}/src/router/**"],
        "fe-angular" => ["{fe}/src/app/app.config.ts", "{fe}/src/app/app.routes.ts"],
        "fe-nextjs" => ["{fe}/src/app/layout.tsx"],
        "data-efcore-postgres" or "data-efcore-sqlserver" => ["{be}/src/*Infrastructure*/**/*DbContext.cs"],
        "data-prisma" => ["{app}/prisma/schema.prisma"],
        _ => [],
    };
}
