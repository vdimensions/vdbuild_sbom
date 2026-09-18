rm -rf ./*.slnx src/**/*.csproj  src/**/*.targets  src/**/bin src/**/obj dist
dotnet run TargetGen.cs
dotnet restore
dotnet pack -c Release