rm -rf ./*.slnx src/**/*.csproj src/**/*.targets src/**/bin src/**/obj dist
dotnet run TargetGen.cs
dotnet restore
dotnet pack -p:VersionPrefix=$1 -p:VersionSuffix=$2 -c Release