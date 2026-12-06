# .NET 10 Upgrade

**Target framework**: `net10.0`
**Flow mode**: Automatic

## Upgrade Options

### Strategy
- Upgrade Strategy: All-at-Once

### Compatibility
- Unsupported API Handling: Fix Inline

## Strategy
**Selected**: All-at-Once
**Rationale**: The solution contains one SDK-style ASP.NET Core project targeting net8.0, so a single coordinated upgrade avoids unnecessary staging and multi-targeting.

### Execution Constraints
- Upgrade the project, its target-framework-aligned packages, and API fixes as one atomic change.
- Resolve API compatibility findings inline; do not leave stubs or deferred fixes.
- Restore and build the project after the coordinated changes; use build diagnostics to address compilation failures.
- Run applicable tests after the upgrade, then perform a final vulnerability audit.
