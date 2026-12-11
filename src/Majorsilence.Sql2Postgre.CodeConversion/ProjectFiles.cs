using System.Text.RegularExpressions;
using Majorsilence.Sql2Postgre.Model;
using Microsoft.CodeAnalysis.Text;

namespace Majorsilence.Sql2Postgre.CodeConversion;

/// <summary>
/// Project files (<c>.csproj</c>, <c>.vbproj</c>) and central package versions
/// (<c>Directory.Packages.props</c>): the SQL Server packages become their Npgsql counterparts,
/// the EF Core provider at the version that matches the EF Core major. The file's text is edited
/// in place, so everything else in it stays as it was.
/// </summary>
public static partial class ProjectFiles
{
    public static bool Is(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".vbproj"
        || Path.GetFileName(path).Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase);

    /// <summary>Npgsql's EF Core provider and Npgsql itself for each EF Core major version.</summary>
    private static readonly Dictionary<int, (string Provider, string Npgsql)> Versions = new()
    {
        [8] = ("8.0.11", "8.0.9"),
        [9] = ("9.0.4", "9.0.5"),
        [10] = ("10.0.3", "10.0.3"),
    };

    private static readonly Dictionary<string, string> Packages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.EntityFrameworkCore.SqlServer"] = "Npgsql.EntityFrameworkCore.PostgreSQL",
        ["Microsoft.EntityFrameworkCore.SqlServer.NetTopologySuite"] = "Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite",
        ["Microsoft.Data.SqlClient"] = "Npgsql",
        ["System.Data.SqlClient"] = "Npgsql",
    };

    /// <summary>pgvector's Npgsql plugin (pgvector-dotnet, MIT), approved for converted projects on 2026-12-11 (WP A.18).</summary>
    public const string Pgvector = "Pgvector";

    /// <summary>The Pgvector version written; it needs Npgsql 8.0.5 or later, as every Npgsql version above is.</summary>
    public const string PgvectorVersion = "0.3.2";

    /// <summary>pgvector's EF Core plugin (pgvector-dotnet, MIT), approved with <see cref="Pgvector"/> (WP A.19).</summary>
    public const string PgvectorEfCore = "Pgvector.EntityFrameworkCore";

    /// <summary>Its version for an EF Core major: 0.3.0 needs Npgsql's provider 9.0.1 or later, 0.2.2 works with 8.</summary>
    public static string PgvectorEfCoreVersion(int efMajor) => efMajor <= 8 ? "0.2.2" : "0.3.0";

    /// <summary>The project file, or <c>Directory.Packages.props</c>, of a folder: whether one of the code's project folders is that folder or below it.</summary>
    public static bool Covers(string relativePath, IEnumerable<string> projectFolders)
    {
        string folder = Path.GetDirectoryName(relativePath) ?? "";
        bool props = !Path.GetExtension(relativePath).EndsWith("proj", StringComparison.OrdinalIgnoreCase);
        return projectFolders.Any(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase)
                                       || props && (folder.Length == 0 || f.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                                                    || f.StartsWith(folder + '/', StringComparison.OrdinalIgnoreCase)));
    }

    /// <param name="pgvector">The project's code uses vectors (<see cref="CodeHelpers.SqlVector"/>): add the Pgvector package.</param>
    /// <param name="pgvectorEfCore">Its EF Core model uses them: add Pgvector.EntityFrameworkCore where the EF Core provider is referenced.</param>
    public static CodeFileResult Convert(string relativePath, string text, bool pgvector = false, bool pgvectorEfCore = false)
    {
        var edits = new List<CodeEdit>();
        var diagnostics = new List<Diagnostic>();
        var lines = SourceText.From(text).Lines;
        // The EF Core major the project uses decides the provider's and Npgsql's versions.
        int? efMajor = Elements().Matches(text).Select(m => (Include: Attribute(m.Value, "Include"), Version: Attribute(m.Value, "Version") ?? Attribute(m.Value, "VersionOverride")))
            .Where(p => p.Include?.Value.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) == true && p.Version is not null)
            .Select(p => int.TryParse(p.Version!.Value.Split('.')[0], out int major) ? major : (int?)null).FirstOrDefault(m => m is not null);
        bool hasEf = Elements().Matches(text).Any(m => Attribute(m.Value, "Include")?.Value.Equals("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.OrdinalIgnoreCase) == true);

        foreach (Match element in Elements().Matches(text))
        {
            if (Attribute(element.Value, "Include") is not { } include || !Packages.TryGetValue(include.Value, out var replacement))
                continue;
            edits.Add(new CodeEdit(new TextSpan(element.Index + include.Index, include.Length), replacement, $"{include.Value} → {replacement}"));
            var version = Attribute(element.Value, "Version") ?? Attribute(element.Value, "VersionOverride");
            string? newVersion = null;
            if (version is not null)
            {
                int major = int.TryParse(version.Value.Split('.')[0], out int m) ? m : 0;
                if (replacement.StartsWith("Npgsql.EntityFrameworkCore", StringComparison.Ordinal))
                    newVersion = Versions.TryGetValue(major, out var v) ? v.Provider : null;
                else
                    newVersion = Versions.TryGetValue(efMajor ?? 10, out var v) ? v.Npgsql : null;
                if (newVersion is not null)
                    edits.Add(new CodeEdit(new TextSpan(element.Index + version.Index, version.Length), newVersion, $"version {version.Value} → {newVersion}"));
            }
            var position = lines.GetLinePosition(element.Index);
            diagnostics.Add(new Diagnostic(DiagnosticCodes.PackageReplaced, newVersion is null && version is not null ? Severity.Warning : Severity.Info,
                new ObjectName("", relativePath),
                newVersion is null && version is not null
                    ? $"{include.Value} {version.Value} becomes {replacement}; set its version by hand (the matching release for this EF Core version is not known here)."
                    : $"{include.Value} becomes {replacement}{(newVersion is null ? "" : " " + newVersion)}.",
                new Model.SourceSpan(position.Line + 1, position.Character + 1, element.Length)));
            if (hasEf && include.Value.Contains("SqlClient", StringComparison.OrdinalIgnoreCase) && version is not null)
                diagnostics.Add(new Diagnostic(DiagnosticCodes.PackageReplaced, Severity.Info, new ObjectName("", relativePath),
                    "The EF Core provider brings Npgsql with it; this reference can go if the code uses Npgsql only through EF Core.",
                    new Model.SourceSpan(position.Line + 1, position.Character + 1, element.Length)));
        }
        if (pgvector)
            AddPgvector(relativePath, text, lines, edits, diagnostics);
        if (pgvectorEfCore)
            AddPgvectorEfCore(relativePath, text, lines, efMajor ?? 10, edits, diagnostics);
        string converted;
        try
        {
            converted = EditEngine.Apply(text, edits);
        }
        catch (OverlappingEditsException ex)
        {
            diagnostics.Add(new Diagnostic(DiagnosticCodes.InternalError, Severity.Error, new ObjectName("", relativePath), ex.Message));
            return new CodeFileResult(relativePath, "MSBuild", text, [], diagnostics);
        }
        return new CodeFileResult(relativePath, "MSBuild", converted, edits, diagnostics);
    }

    /// <summary>
    /// The Pgvector package, after the element of the Npgsql (or SqlClient, or EF Core provider)
    /// package: a PackageReference with a version where that one has one, without under central
    /// package management, and a PackageVersion in <c>Directory.Packages.props</c>.
    /// </summary>
    private static void AddPgvector(string relativePath, string text, TextLineCollection lines, List<CodeEdit> edits, List<Diagnostic> diagnostics)
    {
        var elements = Elements().Matches(text);
        if (elements.Any(m => Attribute(m.Value, "Include")?.Value.Equals(Pgvector, StringComparison.OrdinalIgnoreCase) == true))
            return;
        var anchor = elements.FirstOrDefault(m => Attribute(m.Value, "Include")?.Value is { } include
                                                  && (Packages.ContainsKey(include) || include.Equals("Npgsql", StringComparison.OrdinalIgnoreCase)
                                                      || include.StartsWith("Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.OrdinalIgnoreCase)));
        bool props = Path.GetFileName(relativePath).Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase);
        string kind = props ? "PackageVersion" : "PackageReference";
        if (anchor is null)
        {
            diagnostics.Add(new Diagnostic(DiagnosticCodes.PackageReplaced, Severity.Warning, new ObjectName("", relativePath),
                $"The project's code uses vectors, which it reads and writes through pgvector's Npgsql plugin: add <{kind} Include=\"{Pgvector}\" Version=\"{PgvectorVersion}\" /> "
                + "(the converter found no Npgsql or SqlClient package here to put it next to)."));
            return;
        }
        bool versioned = AddAfter(anchor, text, lines, props, Pgvector, PgvectorVersion, $"{Pgvector} added (pgvector's Npgsql plugin)", edits);
        string version = props || versioned ? $" Version=\"{PgvectorVersion}\"" : "";
        var position = lines.GetLinePosition(anchor.Index);
        diagnostics.Add(new Diagnostic(DiagnosticCodes.PackageReplaced, Severity.Info, new ObjectName("", relativePath),
            $"{Pgvector}{(version.Length > 0 ? " " + PgvectorVersion : "")} added: pgvector's Npgsql plugin (MIT), which the converted code uses to read and write vectors. It needs Npgsql 8.0.5 or later."
            + (props || version.Length > 0 ? "" : $" Under central package management, Directory.Packages.props needs <PackageVersion Include=\"{Pgvector}\" Version=\"{PgvectorVersion}\" /> (added when sql2pg code converts that file too)."),
            new Model.SourceSpan(position.Line + 1, position.Character + 1, anchor.Length)));
    }

    /// <summary>Pgvector.EntityFrameworkCore, after the EF Core provider's element; nothing where there is none.</summary>
    private static void AddPgvectorEfCore(string relativePath, string text, TextLineCollection lines, int efMajor, List<CodeEdit> edits, List<Diagnostic> diagnostics)
    {
        var elements = Elements().Matches(text);
        if (elements.Any(m => Attribute(m.Value, "Include")?.Value.Equals(PgvectorEfCore, StringComparison.OrdinalIgnoreCase) == true))
            return;
        var anchor = elements.FirstOrDefault(m => Attribute(m.Value, "Include")?.Value is { } include
                                                  && (include.Equals("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.OrdinalIgnoreCase)
                                                      || include.Equals("Npgsql.EntityFrameworkCore.PostgreSQL", StringComparison.OrdinalIgnoreCase)));
        if (anchor is null)
            return;
        bool props = Path.GetFileName(relativePath).Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase);
        string number = PgvectorEfCoreVersion(efMajor);
        bool versioned = AddAfter(anchor, text, lines, props, PgvectorEfCore, number, $"{PgvectorEfCore} added (pgvector's EF Core plugin)", edits);
        var position = lines.GetLinePosition(anchor.Index);
        diagnostics.Add(new Diagnostic(DiagnosticCodes.PackageReplaced, Severity.Info, new ObjectName("", relativePath),
            $"{PgvectorEfCore}{(props || versioned ? " " + number : "")} added: pgvector's EF Core plugin (MIT), with which the converted model reads, writes and searches vectors."
            + (props || versioned ? "" : $" Under central package management, Directory.Packages.props needs <PackageVersion Include=\"{PgvectorEfCore}\" Version=\"{number}\" /> (added when sql2pg code converts that file too)."),
            new Model.SourceSpan(position.Line + 1, position.Character + 1, anchor.Length)));
    }

    /// <summary>
    /// A package element after <paramref name="anchor"/>, with a version in a props file or where
    /// the anchor has one. Whether the anchor has one.
    /// </summary>
    private static bool AddAfter(Match anchor, string text, TextLineCollection lines, bool props, string package, string number, string reason, List<CodeEdit> edits)
    {
        string tag = anchor.Groups[1].Value;
        int end = anchor.Index + anchor.Length;
        bool versioned = Attribute(anchor.Value, "Version") is not null;
        if (!anchor.Value.EndsWith("/>", StringComparison.Ordinal)
            && text.IndexOf("</" + tag + ">", end, StringComparison.OrdinalIgnoreCase) is var close and >= 0)
        {
            // <PackageReference Include="…"><Version>…</Version></PackageReference>
            versioned |= text[end..close].Contains("<Version>", StringComparison.OrdinalIgnoreCase);
            end = close + tag.Length + 3;
        }
        var line = lines.GetLineFromPosition(anchor.Index);
        string indent = text[line.Start..anchor.Index];
        if (indent.Trim().Length > 0)
            indent = "";
        string version = props || versioned ? $" Version=\"{number}\"" : "";
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        edits.Add(new CodeEdit(new TextSpan(end, 0), $"{newLine}{indent}<{tag} Include=\"{package}\"{version} />", reason));
        return versioned;
    }

    /// <summary>An attribute's value, with its position relative to the element.</summary>
    private sealed record AttributeValue(string Value, int Index, int Length);

    private static AttributeValue? Attribute(string element, string name)
    {
        var m = Regex.Match(element, $@"\b{name}\s*=\s*(""(?<v>[^""]*)""|'(?<v>[^']*)')");
        return m.Success ? new AttributeValue(m.Groups["v"].Value, m.Groups["v"].Index, m.Groups["v"].Length) : null;
    }

    [GeneratedRegex(@"<(PackageReference|PackageVersion)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Elements();
}
