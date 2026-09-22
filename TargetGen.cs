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
var definitions = new List<ReferenceDefinition>();
var projects = new HashSet<string>();

var currentDirectory = Directory.GetCurrentDirectory();
RecursivelyCollectDirectoryStructure(currentDirectory, directories);

for (int i = 0, c = directories.Count; i < c; i++)
{
    referenceDefs.AddRange(Directory.GetFiles(directories[i], "versions.jsonc"));
}

for (int i = 0, c = referenceDefs.Count; i < c; i++)
{
    CollectReferenceDefinition(options, referenceDefs[i], definitions);
}

for (int i = 0, c = definitions.Count; i < c; i++)
{
    Console.WriteLine("Writing definition {0}", definitions[i].Name);
    WriteReferenceDefinition(options, definitions[i], projects);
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

static void CollectReferenceDefinition(Options options, string definitionFile, ICollection<ReferenceDefinition> referenceDefinitions)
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
            baseDirectory,
            referenceName,
            $"{options.BrandPrefix}{referenceName}",
            versionDefinitions
        );

        referenceDefinitions.Add(referenceDefinition);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"> An error occurred: {ex.Message}\n{ex.StackTrace}");
    }
}

static void WriteToFile(string outputFilePath, Action<StreamWriter> writeAction)
{
    using var stream = File.Open(outputFilePath, FileMode.Create);
    using var writer = new StreamWriter(stream, Encoding.UTF8);
    writeAction(writer);
    writer.Flush();
    stream.Flush();
}

static void WriteReferenceDefinition(Options options, ReferenceDefinition referenceDefinition, ICollection<string> projects)
{
    var outputFolder = referenceDefinition.LocationPath;
    if (!Directory.Exists(outputFolder))
    {
        Directory.CreateDirectory(outputFolder);
    }

    foreach (var targetFrameworkDefinition in referenceDefinition.TargetFrameworkDefinitions)
    {
        var dirPath = Path.Combine(outputFolder, "build", targetFrameworkDefinition.TargetFramework);
        if (!Directory.Exists(dirPath))
        {
            Directory.CreateDirectory(dirPath);
        }
        var isTargetRemoved = targetFrameworkDefinition.VersionRange == null;
        if (isTargetRemoved)
        {
            // WriteToFile(
            //     Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.targets"), 
            //     (writer) => 
            //     {
            //         WriteTargetFile(options, referenceDefinition, targetFrameworkDefinition, "Remove", writer);
            //     }
            // );
        }
        else
        {
            // WriteToFile(
            //     Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.props"),
            //     (writer) => 
            //     {
            //         WriteTargetFile(options, referenceDefinition, targetFrameworkDefinition, "Include", writer);
            //     }
            // );
            WriteToFile(
                Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.props"),
                (writer) =>
                {
                    WriteTargetFile(options, referenceDefinition, targetFrameworkDefinition, "Include", writer);
                }
            );
        }
    }
    if (referenceDefinition.TargetFrameworkDefinitionFallback != null)
    {
        var dirPath = Path.Combine(outputFolder, "build");
        if (!Directory.Exists(dirPath))
        {
            Directory.CreateDirectory(dirPath);
        }
        var isTargetRemoved = referenceDefinition.TargetFrameworkDefinitionFallback.VersionRange == null;
        if (!isTargetRemoved)
        {
            WriteToFile(
                Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.props"),
                (writer) =>
                {
                    WriteTargetFile(options, referenceDefinition, referenceDefinition.TargetFrameworkDefinitionFallback, "Include", writer);
                }
            );
        }
    }

    // var targetOuptutFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.targets");
    // WriteToFile(targetOuptutFile, (writer) => {
    //     WriteTargetFile(options, referenceDefinition, writer);
    // });

    var msbuildOutputFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.csproj");
    WriteToFile(msbuildOutputFile, (writer) => {
        WriteProjectFile(options, referenceDefinition.Name, writer);
    });
    projects.Add(msbuildOutputFile);
}

static void WriteProjectFile(Options options, string name, StreamWriter writer)
{
    writer.Write("""
<?xml version="1.0" encoding="utf-8"?>
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <Description>
      VDimensions SBOM wrapper for the '{0} dependency.
    </Description>
  </PropertyGroup>
</Project>
""", name);
}

static void CreateSlnx(Options options, IReadOnlyCollection<string> projects, string currentDirectory, string indentStr)
{
    var slnxFile = $"{options.BrandPrefix}slnx";
    WriteToFile(slnxFile, (writer) => {
        writer.WriteLine("<Solution>");
        foreach (var project in projects)
        {
            var projectPath = project.StartsWith(currentDirectory, StringComparison.Ordinal)
                ? project.Substring(currentDirectory.Length).TrimStart('/').TrimStart('\\')
                : project;
            writer.WriteLine("{0}<Project Path=\"{1}\" />", indentStr, projectPath);
        }
        writer.WriteLine("</Solution>");
    });
}

static void WriteTargetFile(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, string instruction, StreamWriter writer)
{
    writer.WriteLine("<Project>");

    string indent1 = "  ";
    string indent2 = $"{indent1}{indent1}";

    writer.WriteLine("{0}<!-- TFM: {1} -->", indent1, targetFrameworkDefinition.TargetFramework);
    WritePackageVersion(options, referenceDefinition, targetFrameworkDefinition, instruction, writer, indent1, indent2);

    writer.WriteLine("</Project>");
}

static void WritePackageVersion(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, string instruction, TextWriter writer, string indentStr, string innerIndentStr)
{
    WritePackageVersionItemGroup(referenceDefinition, targetFrameworkDefinition, instruction, writer, indentStr, innerIndentStr);
    if (!options.OnlyEmitManagePackageVersionsCentrally)
    {
        WritePackageReferenceItemGroup(referenceDefinition, targetFrameworkDefinition, instruction, writer, indentStr, innerIndentStr);
    }
}

static void WritePackageVersionItemGroup(ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, string instruction, TextWriter writer, string indentStr, string innerIndentStr)
{
    if (targetFrameworkDefinition != null)
    {
        if (targetFrameworkDefinition.VersionRange != null)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' == 'true' \">", indentStr);
            if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
            {
                writer.WriteLine("{0}<PackageVersion {1}=\"{2}\" Version=\"{3}\" />", innerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            }
            else
            {
                writer.WriteLine("{0}<PackageVersion {1}=\"{2}\" Version=\"{3}\" Condition=\" '$(OutputType)' != 'Library' \" />", innerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
                writer.WriteLine("{0}<PackageVersion {1}=\"{2}\" Version=\"{3}\" Condition=\" '$(OutputType)' == 'Library' \" />", innerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
            }
            writer.WriteLine("{0}<PackageReference {1}=\"{2}\" />", innerIndentStr, instruction, referenceDefinition.Name);
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
        // else
        // {
        //     writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' == 'true' \">", indentStr);
        //     writer.WriteLine("{0}<PackageVersion Remove=\"{1}\" />", innerIndentStr, referenceDefinition.Name);
        //     writer.WriteLine("{0}</ItemGroup>", indentStr);
        // }
    }
    else
    {
        writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
        writer.WriteLine("{0}<PackageVersion {1}=\"{2}\" />", innerIndentStr, instruction, referenceDefinition.Name);
        writer.WriteLine("{0}</ItemGroup>", indentStr);
    }
}

static void WritePackageReferenceItemGroup(ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, string instruction, TextWriter writer, string indentStr, string innnerIndentStr)
{
    if (targetFrameworkDefinition != null)
    {
        if (targetFrameworkDefinition.VersionRange != null)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
            if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
            {
                writer.WriteLine("{0}<PackageReference {1}=\"{2}\" Version=\"{3}\" IncludeAssets=\"all\" />", innnerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            }
            else
            {
                writer.WriteLine("{0}<PackageReference {1}=\"{2}\" Version=\"{3}\" Condition=\" '$(OutputType)' != 'Library' \" IncludeAssets=\"all\" />", innnerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
                writer.WriteLine("{0}<PackageReference {1}=\"{2}\" Version=\"{3}\" Condition=\" '$(OutputType)' == 'Library' \" IncludeAssets=\"all\" />", innnerIndentStr, instruction, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
            }
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
        // else
        // {
        //     writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
        //     writer.WriteLine("{0}<PackageReference Remove=\"{1}\" />", innnerIndentStr, referenceDefinition.Name);
        //     writer.WriteLine("{0}</ItemGroup>", indentStr);
        // }
    }
    else
    {
        writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
        writer.WriteLine("{0}<PackageReference {1}=\"{2}\" IncludeAssets=\"all\" />", innnerIndentStr, instruction, referenceDefinition.Name);
        writer.WriteLine("{0}</ItemGroup>", indentStr);
    }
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

    public TargetFrameworkDefinition WithVersion(string version) => WithVersionRange(version, version);
    public TargetFrameworkDefinition WithVersionRange(string minVersion, string maxVersion)
    {
        return new TargetFrameworkDefinition(
            TargetFramework,
            new VersionRange(minVersion, maxVersion)
        );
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


    public static ReferenceDefinition Create(string locationPath, string name, string targetFileName, VersionDefinition versionDefinitions)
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
            return new ReferenceDefinition(locationPath, name, targetFileName, Array.Empty<TargetFrameworkDefinition>(), fallbackDefinition);
        }
        else
        {
            return new ReferenceDefinition(locationPath, name, targetFileName, targetFrameworkDefinitions, fallbackDefinition);
        }
    }

    private ReferenceDefinition(
        string locationPath,
        string name,
        string? targetFileName,
        IReadOnlyList<TargetFrameworkDefinition> targetFrameworkDefinitions,
        TargetFrameworkDefinition? targetFrameworkDefinitionFallback = null)
    {
        LocationPath = locationPath;
        Name = name;
        TargetFileName = targetFileName ?? name;
        TargetFrameworkDefinitions = targetFrameworkDefinitions;
        TargetFrameworkDefinitionFallback = targetFrameworkDefinitionFallback;
    }

    public string LocationPath { get; }
    public string Name { get; }
    public string TargetFileName { get; }
    public IReadOnlyList<TargetFrameworkDefinition> TargetFrameworkDefinitions { get; }
    public TargetFrameworkDefinition? TargetFrameworkDefinitionFallback { get; }
}
#endregion