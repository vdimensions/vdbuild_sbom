rm -rf ./*.slnx src/**/*.csproj src/**/build src/**/bin src/**/obj dist
dotnet run TargetGen.cs
#dotnet pack -p:VersionPrefix=$1 -p:VersionSuffix=$2 -c Release