# .NET 10 Upgrade Plan

## Upgrade Options

| Option | Selected | Why |
|--------|----------|-----|
| Upgrade Strategy | All-at-Once | The solution contains one modern .NET project, so a single coordinated upgrade is the simplest approach. |
| Unsupported API Handling | Fix Inline | The assessment found 1 binary-incompatible and 8 source-incompatible API findings in the project. |

### Selected Strategy
**All-at-Once** — All projects upgraded simultaneously in a single operation.
**Rationale**: One SDK-style ASP.NET Core project targets net8.0, with no project dependency graph to stage.

## Project Group

- **ASP.NET Core application**: `BeautyArtists\BeautyArtists.csproj` (net8.0 → net10.0)

### 01-upgrade-beautyartists: Upgrade BeautyArtists to .NET 10

Upgrade the single SDK-style ASP.NET Core project, `BeautyArtists\BeautyArtists.csproj`, from net8.0 to net10.0. The assessment reports 1 binary-incompatible, 8 source-incompatible, and 23 behavioral API findings across 8 files, plus 9 recommended package updates. Check the detailed assessment for affected API locations and preserve the existing application behavior while resolving findings inline.

Align the ASP.NET Core, EF Core, and `System.Security.Cryptography.Pkcs` packages with the target framework (10.0.15), and update `Microsoft.VisualStudio.Web.CodeGeneration.Design` to 10.0.3. Keep the NuGet security overrides compatible with the upgraded code-generation tooling (`NuGet.Packaging` and `NuGet.Protocol` 8.0.0; `SQLitePCLRaw.lib.e_sqlite3` 2.1.13). Replace the ImageSharp upload processing with MIT-licensed SkiaSharp while preserving EXIF orientation, a 1200×1200 maximum size, and JPEG quality 80; remove the now-unneeded ImageSharp and redundant explicit XML cryptography package references. Update the GitHub Actions deployment workflow to use the .NET 10 SDK as well. The project has no `global.json`, and the .NET 10 SDK is installed. Restore, build Debug and Release, and resolve compile errors in this task.

**Done when**: The project targets net10.0, restores and builds without errors, and the identified binary/source API incompatibilities are resolved without deferred stubs.

### 02-final-validation: Validate the upgraded solution

Run a final solution build and all applicable automated tests after the upgrade task completes. Check the resolved dependency graph for known vulnerable packages and ensure the targeted dependency updates did not introduce package conflicts. The assessment reports no test project recommended for test coverage; run any tests already present in the solution if discoverable.

**Done when**: The solution builds successfully, applicable tests pass, and the final vulnerability scan reports no vulnerable packages.
