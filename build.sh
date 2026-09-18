rm -rf ./*.slnx src/**/*.csproj src/**/bin src/**/obj dist
dotnet run TargetGen.cs
dotnet nuget locals all --clear
dotnet pack -p:VersionPrefix=$1 -p:VersionSuffix=$2 -c Release