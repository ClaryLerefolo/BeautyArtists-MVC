# 01-upgrade-beautyartists: Upgrade BeautyArtists to .NET 10

Upgrade the single SDK-style ASP.NET Core project, `BeautyArtists\BeautyArtists.csproj`, from net8.0 to net10.0. The assessment reports 1 binary-incompatible, 8 source-incompatible, and 23 behavioral API findings across 8 files, plus 9 recommended package updates. Check the detailed assessment for affected API locations and preserve the existing application behavior while resolving findings inline.

Align the ASP.NET Core, EF Core, and cryptography package versions with the target framework (assessment recommendations: 10.0.15; `Microsoft.VisualStudio.Web.CodeGeneration.Design`: 10.0.3). The project already has no `global.json`; the .NET 10 SDK is installed. Restore and build the upgraded project and correct all compile errors in this task.

**Done when**: The project targets net10.0, restores and builds without errors, and the identified binary/source API incompatibilities are resolved without deferred stubs.
