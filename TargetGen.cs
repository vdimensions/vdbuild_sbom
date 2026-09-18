using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
// TODO: parse from args
var options = new Options()
{
    BrandPrefix = "VDimensions.Sbom."
};

var directories = new List<string>();
var referenceDefs = new List<string>();
var projects = new HashSet<string>();

var currentDirectory = Directory.GetCurrentDirectory();
RecursivelyCollectDirectoryStructure(currentDirectory, directories);

for (int i = 0, c = directories.Count; i < c; i++)
{
    referenceDefs.AddRange(Directory.GetFiles(directories[i], "versions.jsonc"));
}

for (int i = 0, c = referenceDefs.Count; i < c; i++)
{
    ExpandDefinition(options, referenceDefs[i], projects);
}

CreateSlnx(options, projects, currentDirectory, "  ");

return;

#region Functions

static void RecursivelyCollectDirectoryStructure(string directory, ICollection<string> directories)
{
    directories.Add(directory);
    foreach (var d in Directory.GetDirectories(directory))
    {
        RecursivelyCollectDirectoryStructure(d, directories);
    }
}

static void ExpandDefinition(Options options, string definitionFile, ICollection<string> projects)
{
    try
    {
        using var inputStream = File.OpenRead(definitionFile);
        var parseOptions = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
        };
        var outerDictionary = JsonDocument.Parse(inputStream, parseOptions).RootElement.EnumerateObject().ToDictionary(
            property => property.Name.Trim(),
            property => {
                return property.Value.EnumerateObject().ToDictionary(
                    p => p.Name.Trim(),
                    p => p.Value.ToString().Trim(),
                    StringComparer.Ordinal
                );
            },
            StringComparer.OrdinalIgnoreCase
        );
        var versionDefinitions = new VersionDefinition(
            (IReadOnlyDictionary<string, string>) outerDictionary[nameof(VersionDefinition.Min)],
            (IReadOnlyDictionary<string, string>) outerDictionary[nameof(VersionDefinition.Max)]
        );
        var baseDirectory = Path.GetDirectoryName(definitionFile)!;
        var referenceName = new DirectoryInfo(baseDirectory).Name;
        var referenceDefinition = ReferenceDefinition.Create(
            referenceName,
            $"{options.BrandPrefix}{referenceName}",
            versionDefinitions
        );
        
        var outputFolder = baseDirectory;
        if (!Directory.Exists(outputFolder))
        {
            Directory.CreateDirectory(outputFolder);
        }

        var targetOuptutFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.targets");
        using var targetOutputStream = File.Open(targetOuptutFile, FileMode.Create);
        WriteTargetFile(options, referenceDefinition, targetOutputStream);

        #region Write msbuild project
        var msbuildOutputFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.csproj");
        using var msbuildFileStream = File.Open(msbuildOutputFile, FileMode.Create);
        using var msbuildWriter = new StreamWriter(msbuildFileStream, Encoding.UTF8);
        msbuildWriter.Write("""
<?xml version="1.0" encoding="utf-8"?>
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <Description>
      VDimensions SBOM wrapper for the '{0} dependency.
    </Description>
  </PropertyGroup>
</Project>
""", referenceDefinition.Name);
        msbuildWriter.Flush();
        projects.Add(msbuildOutputFile);
        #endregion
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"> An error occurred: {ex.Message}\n{ex.StackTrace}");
    }
}

static void CreateSlnx(Options options, IReadOnlyCollection<string> projects, string currentDirectory, string indentStr)
{
    var slnxFile = $"{options.BrandPrefix}slnx";
    using var slnxFileStream = File.Open(slnxFile, FileMode.Create);
    using var slnxWriter = new StreamWriter(slnxFileStream, Encoding.UTF8);
    slnxWriter.WriteLine("<Solution>");
    foreach (var project in projects)
    {
        var projectPath = project.StartsWith(currentDirectory, StringComparison.Ordinal)
            ? project.Substring(currentDirectory.Length).TrimStart('/').TrimStart('\\')
            : project;
        slnxWriter.WriteLine("{0}<Project Path=\"{1}\" />", indentStr, projectPath);
    }
    slnxWriter.WriteLine("</Solution>");
    slnxWriter.Flush();
}

static void WriteTargetFile(Options options, ReferenceDefinition referenceDefinition, Stream outputStream)
{
    using var writer = new StreamWriter(outputStream, Encoding.UTF8);
    writer.WriteLine("<Project>");

    string indent1 = "  ";
    string indent2 = $"{indent1}{indent1}";
    string indent3 = $"{indent1}{indent2}";
    string indent4 = $"{indent1}{indent3}";

    if (referenceDefinition.TargetFrameworkDefinitions.Count > 0)
    {
        writer.WriteLine("{0}<Choose>", indent1);
        foreach (var targetFrameworkDefinition in referenceDefinition.TargetFrameworkDefinitions)
        {
            writer.WriteLine("{0}<When Condition=\" '$(TargetFramework)' == '{1}' \">", indent2, targetFrameworkDefinition.TargetFramework);
            WritePackageVersion(options, referenceDefinition, targetFrameworkDefinition, writer, indent3, indent4);
            writer.WriteLine("{0}</When>", indent2);
        }
        if (referenceDefinition.TargetFrameworkDefinitionFallback != null)
        {
            writer.WriteLine("{0}<Otherwise>", indent2);
            WritePackageVersion(options, referenceDefinition, referenceDefinition.TargetFrameworkDefinitionFallback, writer, indent3, indent4);
            writer.WriteLine("{0}</Otherwise>", indent2);
        }
        writer.WriteLine("{0}</Choose>", indent1);
    }
    else if (referenceDefinition.TargetFrameworkDefinitionFallback != null)
    {
        WritePackageVersion(options, referenceDefinition, referenceDefinition.TargetFrameworkDefinitionFallback, writer, indent1, indent2);
    }

    writer.WriteLine("</Project>");
    writer.Flush();
}

static void WritePackageVersion(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, TextWriter writer, string indentStr, string innerIndentStr)
{
    WritePackageVersionItemGroup(referenceDefinition, targetFrameworkDefinition, writer, indentStr, innerIndentStr);
    if (!options.OnlyEmitManagePackageVersionsCentrally)
    {
        WritePackageReferenceItemGroup(referenceDefinition, targetFrameworkDefinition, writer, indentStr, innerIndentStr);
    }
}

static void WritePackageVersionItemGroup(ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, TextWriter writer, string indentStr, string innerIndentStr)
{
    writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' == 'true' \">", indentStr);
    if (targetFrameworkDefinition.VersionRange != null)
    {
        if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
        {
            writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
        }
        else
        {
            writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' != 'Library' \" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' == 'Library' \" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
        }
    }
    else
    {
        writer.WriteLine("{0}<PackageVersion Remove=\"{1}\" />", innerIndentStr, referenceDefinition.Name);
    }
    writer.WriteLine("{0}</ItemGroup>", indentStr);
}

static void WritePackageReferenceItemGroup(ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, TextWriter writer, string indentStr, string innnerIndentStr)
{
    writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
    if (targetFrameworkDefinition.VersionRange != null)
    {
        if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
        {
            writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
        }
        else
        {
            writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' != 'Library' \" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' == 'Library' \" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
        }
    }
    else
    {
        writer.WriteLine("{0}<PackageReference Remove=\"{1}\" />", innnerIndentStr, referenceDefinition.Name);
    }
    writer.WriteLine("{0}</ItemGroup>", indentStr);
}
#endregion

#region Classes
public sealed class Options
{
    public bool OnlyEmitManagePackageVersionsCentrally { get; set; } = false;
    public string? OutputTargetsFile { get; set; } = null;
    public string? BrandPrefix { get; set; }
}

public sealed class VersionDefinition
{
    public VersionDefinition(IReadOnlyDictionary<string, string> min, IReadOnlyDictionary<string, string> max)
    {
        Min = min;
        Max = max;
    }

    public IReadOnlyDictionary<string, string> Min { get;}

    public IReadOnlyDictionary<string, string> Max { get; }
}

public sealed class VersionRange
{
    public VersionRange(string minVersion, string maxVersion)
    {
        MinVersion = minVersion;
        MaxVersion = maxVersion;
    }

    public string MinVersion { get; }
    public string MaxVersion { get; }
}

public sealed class TargetFrameworkDefinition
{
    public TargetFrameworkDefinition(string targetFramework, VersionRange? versionRange)
    {
        TargetFramework = targetFramework;
        VersionRange = versionRange;
    }

    public string TargetFramework { get; }
    public VersionRange? VersionRange { get; }
}

public sealed class ReferenceDefinition
{
    private static readonly string[][] DotnetVersionGroups =
    [
        [
            "net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "net5.0"
        ],
        [
            "netcoreapp3.1", "netcoreapp3.0",
            "netcoreapp2.2", "netcoreapp2.1","netcoreapp2.0",
            "netcoreapp1.1", "netcoreapp1.0"
        ],
        [
            "netstandard2.1", "netstandard2.0",
            "netstandard1.6", "netstandard1.5", "netstandard1.4", "netstandard1.3", "netstandard1.2", "netstandard1.1", "netstandard1.0"
        ],
        [
            "net481", "net48",
            "net472", "net471", "net47",
            "net463", "net462", "net461", "net46",
            "net452", "net451", "net45",
            "net403", "net40",
            "net35",
            "net20"
        ],
        [ string.Empty ] // fallback group
    ];


    public static ReferenceDefinition Create(string name, string targetFileName, VersionDefinition versionDefinitions)
    {
        var targetFrameworkDefinitions = new List<TargetFrameworkDefinition>(
            Math.Max(versionDefinitions.Max.Count, versionDefinitions.Min.Count)
        );
        TargetFrameworkDefinition? fallbackDefinition = null;
        var totalNonFallbacCount = 0;

        foreach (var versionGroup in DotnetVersionGroups)
        {
            if (versionGroup.Length == 0)
            {
                continue;
            }
            for (int i = 0, c = versionGroup.Length; i < c; i++)
            {
                string? minVersion, maxVersion;
                var tfm = versionGroup[i];
                if (!versionDefinitions.Min.TryGetValue(tfm, out minVersion))
                {
                    for (var j = i + 1; j < c; j++)
                    {
                        if (versionDefinitions.Min.TryGetValue(versionGroup[j], out minVersion))
                        {
                            break;
                        }
                    }
                }
                if (!versionDefinitions.Max.TryGetValue(tfm, out maxVersion))
                {
                    for (var j = i + 1; j < c; j++)
                    {
                        if (versionDefinitions.Max.TryGetValue(versionGroup[j], out maxVersion))
                        {
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(maxVersion))
                    {
                        maxVersion = minVersion;
                    }
                }

                if (string.IsNullOrEmpty(minVersion) || string.IsNullOrEmpty(maxVersion))
                {
                    if (string.IsNullOrEmpty(tfm))
                    {
                        Console.WriteLine($"[miss] {name} tfm=FALLBACK, minVersion={minVersion}, maxVersion={maxVersion}");
                    }
                    else
                    {
                        Console.WriteLine($"[miss] {name} tfm={tfm}, minVersion={minVersion}, maxVersion={maxVersion}");
                        targetFrameworkDefinitions.Add(new TargetFrameworkDefinition(tfm, null));
                    }
                }
                else
                {
                    var versionRange = new VersionRange(minVersion, maxVersion);
                    if (string.IsNullOrEmpty(tfm))
                    {
                        Console.WriteLine($"[hit] {name} tfm=FALLBACK, minVersion={minVersion}, maxVersion={maxVersion}");
                        fallbackDefinition = new TargetFrameworkDefinition(tfm, versionRange);
                    }
                    else
                    {

                        totalNonFallbacCount++;
                        Console.WriteLine($"[hit] {name} tfm={tfm}, minVersion={minVersion}, maxVersion={maxVersion}");
                        targetFrameworkDefinitions.Add(new TargetFrameworkDefinition(tfm, versionRange));
                    }
                }
            }
        }

        if (totalNonFallbacCount == 0)
        {
            return new ReferenceDefinition(name, targetFileName, Array.Empty<TargetFrameworkDefinition>(), fallbackDefinition);
        }
        else
        {
            return new ReferenceDefinition(name, targetFileName, targetFrameworkDefinitions, fallbackDefinition);
        }
    }

    private ReferenceDefinition(string name, string? targetFileName, IReadOnlyList<TargetFrameworkDefinition> targetFrameworkDefinitions, TargetFrameworkDefinition? targetFrameworkDefinitionFallback = null)
    {
        Name = name;
        TargetFileName = targetFileName ?? name;
        TargetFrameworkDefinitions = targetFrameworkDefinitions;
        TargetFrameworkDefinitionFallback = targetFrameworkDefinitionFallback;
    }

    public string Name { get; }
    public string TargetFileName { get; }
    public IReadOnlyList<TargetFrameworkDefinition> TargetFrameworkDefinitions { get; }
    public TargetFrameworkDefinition? TargetFrameworkDefinitionFallback { get; }
}
#endregion