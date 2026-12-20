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
var targets = new LinkedList<string>();
var projects = new LinkedList<string>();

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
    WriteReferenceDefinition(options, definitions[i], targets, projects);
}

if (options.EmitTargetFiles)
{
    CreateMainTarget(options, targets, currentDirectory, "  ");
}
if (options.EmitProjectFiles)
{
    CreateSlnx(options, projects, currentDirectory, "  ");
}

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

static void WriteReferenceDefinition(Options options, ReferenceDefinition referenceDefinition, ICollection<string> targets, ICollection<string> projects)
{
    var outputFolder = referenceDefinition.LocationPath;
    if (!Directory.Exists(outputFolder))
    {
        Directory.CreateDirectory(outputFolder);
    }

    #region Legacy code related to outputting each TFM in its own target
    // foreach (var targetFrameworkDefinition in referenceDefinition.TargetFrameworkDefinitions)
    // {
    //     var dirPath = Path.Combine(outputFolder, "build", targetFrameworkDefinition.TargetFramework);
    //     if (!Directory.Exists(dirPath))
    //     {
    //         Directory.CreateDirectory(dirPath);
    //     }
    //     var isTargetRemoved = targetFrameworkDefinition.VersionRange == null;
    //     if (!isTargetRemoved)
    //     {
    //         WriteToFile(
    //             Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.props"),
    //             (writer) =>
    //             {
    //                 WriteTargetFile_Old(options, referenceDefinition, targetFrameworkDefinition, "Include", writer);
    //             }
    //         );
    //     }
    // }
    // if (referenceDefinition.TargetFrameworkDefinitionFallback != null)
    // {
    //     var dirPath = Path.Combine(outputFolder, "build");
    //     if (!Directory.Exists(dirPath))
    //     {
    //         Directory.CreateDirectory(dirPath);
    //     }
    //     var isTargetRemoved = referenceDefinition.TargetFrameworkDefinitionFallback.VersionRange == null;
    //     if (!isTargetRemoved)
    //     {
    //         WriteToFile(
    //             Path.Combine(dirPath, $"{referenceDefinition.TargetFileName}.props"),
    //             (writer) =>
    //             {
    //                 WriteTargetFile_Old(options, referenceDefinition, referenceDefinition.TargetFrameworkDefinitionFallback, "Include", writer);
    //             }
    //         );
    //     }
    // }
    #endregion

    if (options.EmitTargetFiles)
    {
        var targetFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.targets");
            WriteToFile(
                targetFile,
                (writer) =>
                {
                    WriteTargetFile(options, referenceDefinition, writer);
                }
            );
        var overrideTargetFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.override.targets");
        if (File.Exists(overrideTargetFile))
        {
            targets.Add(overrideTargetFile);
        }
        else
        {
            targets.Add(targetFile);
        }
    }

    if (options.EmitProjectFiles)
    {
        var msbuildOutputFile = Path.Combine(outputFolder, $"{referenceDefinition.TargetFileName}.csproj");
        WriteToFile(
            msbuildOutputFile,
            (writer) => 
            {
                WriteProjectFile(options, referenceDefinition.Name, writer);
            });
        projects.Add(msbuildOutputFile);
    }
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

static void CreateMainTarget(Options options, IReadOnlyCollection<string> targets, string currentDirectory, string indentStr)
{
    var slnxFile = $"{options.BrandPrefix}targets";
    WriteToFile(slnxFile, (writer) => {
        writer.WriteLine("<Project>");
        foreach (var target in targets)
        {
            var targetPath = target.StartsWith(currentDirectory, StringComparison.Ordinal)
                ? target.Substring(currentDirectory.Length).TrimStart('/').TrimStart('\\')
                : target;
            writer.WriteLine("{0}<Import Project=\"{1}\" />", indentStr, targetPath);
        }
        writer.WriteLine("</Project>");
    });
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

// static void WriteTargetFile_Old(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, StreamWriter writer)
// {
//     writer.WriteLine("<Project>");

//     string indent1 = "  ";
//     string indent2 = $"{indent1}{indent1}";

//     writer.WriteLine("{0}<!-- TFM: {1} -->", indent1, targetFrameworkDefinition.TargetFramework);
//     WritePackageVersion(options, referenceDefinition, targetFrameworkDefinition, writer, indent1, indent2);

//     writer.WriteLine("</Project>");
// }

static void WriteTargetFile(Options options, ReferenceDefinition referenceDefinition, StreamWriter writer)
{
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
    WritePackageVersionItemGroup(options, referenceDefinition, targetFrameworkDefinition, writer, indentStr, innerIndentStr);
    WritePackageReferenceItemGroup(options, referenceDefinition, targetFrameworkDefinition, writer, indentStr, innerIndentStr);
}

static void WritePackageVersionItemGroup(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, TextWriter writer, string indentStr, string innerIndentStr)
{
    if (targetFrameworkDefinition != null)
    {
        if (targetFrameworkDefinition.VersionRange != null)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' == 'true' \">", indentStr);
            if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
            {
                writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            }
            else
            {
                writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' != 'Library' OR '$(IsTestProject)' == 'true' \" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
                writer.WriteLine("{0}<PackageVersion Include=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' == 'Library' AND '$(IsTestProject)' != 'true' \" />", innerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
            }
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
        else if (options.EmitRemoveInstructionWhenVersionIsAbsent)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' == 'true' \">", indentStr);
            writer.WriteLine("{0}<PackageVersion Remove=\"{1}\" />", innerIndentStr, referenceDefinition.Name);
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
    }
    else
    {
        // writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
        // writer.WriteLine("{0}<PackageVersion {1}=\"{2}\" />", innerIndentStr, instruction, referenceDefinition.Name);
        // writer.WriteLine("{0}<PackageReference {1}=\"{2}\" IncludeAssets=\"all\" />", innerIndentStr, instruction, referenceDefinition.Name);
        // writer.WriteLine("{0}</ItemGroup>", indentStr);
    }
}

static void WritePackageReferenceItemGroup(Options options, ReferenceDefinition referenceDefinition, TargetFrameworkDefinition targetFrameworkDefinition, TextWriter writer, string indentStr, string innnerIndentStr)
{
    if (targetFrameworkDefinition != null)
    {
        if (targetFrameworkDefinition.VersionRange != null)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
            if (StringComparer.Ordinal.Equals(targetFrameworkDefinition.VersionRange.MaxVersion, targetFrameworkDefinition.VersionRange.MinVersion))
            {
                writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
            }
            else
            {
                writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' != 'Library' OR '$(IsTestProject)' == 'true' \" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MaxVersion);
                writer.WriteLine("{0}<PackageReference Update=\"{1}\" Version=\"{2}\" Condition=\" '$(OutputType)' == 'Library' AND '$(IsTestProject)' != 'true' \" />", innnerIndentStr, referenceDefinition.Name, targetFrameworkDefinition.VersionRange.MinVersion);
            }
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
        else if (options.EmitRemoveInstructionWhenVersionIsAbsent)
        {
            writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
            writer.WriteLine("{0}<PackageReference Remove=\"{1}\" />", innnerIndentStr, referenceDefinition.Name);
            writer.WriteLine("{0}</ItemGroup>", indentStr);
        }
    }
    else
    {
        // writer.WriteLine("{0}<ItemGroup Condition=\" '$(ManagePackageVersionsCentrally)' != 'true' \">", indentStr);
        // writer.WriteLine("{0}<PackageReference {1}=\"{2}\" IncludeAssets=\"all\" />", innnerIndentStr, instruction, referenceDefinition.Name);
        // writer.WriteLine("{0}</ItemGroup>", indentStr);
    }
}
#endregion

#region Classes
public sealed class Options
{
    public bool OnlyEmitManagePackageVersionsCentrally { get; set; } = false;
    public bool EmitRemoveInstructionWhenVersionIsAbsent { get;set; } = true;
    public bool EmitTargetFiles { get;set; } = true;
    public bool EmitProjectFiles { get;set; } = false;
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
            /*"net11.0", */"net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "net5.0"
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

            var c = versionGroup.Length;
            string[] minVersions = new string[c], maxVersions = new string[c];
            string? lastMinVersion = null, lastMaxVersion = null;
            for (var i = c - 1; i >= 0; i--)
            {
                if (versionDefinitions.Min.TryGetValue(versionGroup[i], out var minVersion))
                {
                    minVersions[i] = lastMinVersion = string.IsNullOrEmpty(minVersion) ? null : minVersion;
                }
                else
                {
                    minVersions[i] = lastMinVersion;
                }
            }
            for (var i = 0; i < c; i++)
            {
                if (minVersions[i] == null)
                {
                    continue;
                }
                if (versionDefinitions.Max.TryGetValue(versionGroup[i], out maxVersions[i]))
                {
                    lastMaxVersion = maxVersions[i];
                }
                else
                {
                    maxVersions[i] = lastMaxVersion;
                }
            }

            for (var i = 0; i < c; i++)
            {
                string? tfm = versionGroup[i], minVersion = minVersions[i], maxVersion = maxVersions[i];
                if (string.IsNullOrEmpty(minVersion) && string.IsNullOrEmpty(maxVersion))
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