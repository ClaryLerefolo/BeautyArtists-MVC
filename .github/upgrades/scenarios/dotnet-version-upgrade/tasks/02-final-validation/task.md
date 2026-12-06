# 02-final-validation: Validate the upgraded solution

Run a final solution build and all applicable automated tests after the upgrade task completes. Check the resolved dependency graph for known vulnerable packages and ensure the targeted dependency updates did not introduce package conflicts. The assessment reports no test project recommended for test coverage; run any tests already present in the solution if discoverable.

**Done when**: The solution builds successfully, applicable tests pass, and the final vulnerability scan reports no vulnerable packages.
