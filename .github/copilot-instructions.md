# Unit test generation

When asked to create or update unit tests:

- Read the production code and nearby tests first. Test requested behavior and relevant regressions, not implementation details.
- Locate the solution and production project that contain the code under test. Add tests to that project's existing test project when one exists. If it does not, create a sibling `<ProjectName>.Tests` test project in the same solution, target a compatible framework, and add the project to the solution. Do not assume a repository-wide test-project path or a particular solution name.
- Organize tests by the type of object under test, then by object name (for example, `Services` or `Repositories`, then `AdminProfileOperations`).
- Use NUnit as the testing framework. Mark every test with the `[Test]` attribute. Do not use test setup methods: each test must be self-contained, including creating its required objects and setting up all Moq return values within that test. Code duplication between test methods is acceptable and preferred over shared setup.
- Use Moq for necessary dependencies, but do not mock configuration. Create a `Dictionary<string, string>` with the required values, then build configuration with `ConfigurationBuilder().AddInMemoryCollection(configForTest).Build()`.
- Structure each test using Arrange-Act-Assert sections with clear `// Arrange`, `// Act`, and `// Assert` markers. Define expected values, including error messages, in Arrange; use `const` for values whose types support compile-time constants. Give test methods descriptive names in the form `MethodName_Scenario_ExpectedBehavior()`.
- Use FluentAssertions for validation. Each test should verify only one result and cover relevant valid, invalid, boundary, and failure scenarios. Consider edge cases such as large files, malformed input, and permission errors. Verify relevant mock interactions as well as the primary result.
- Keep tests deterministic and self-contained: do not call real external services or rely on secrets, ambient machine state, or wall-clock timing. For database behavior, prefer SQLite in-memory when relational behavior can be represented; do not make real database calls from unit tests. For API behavior, follow an existing `WebApplicationFactory` test pattern or add one when appropriate, replacing external dependencies with test doubles.
- Ensure files and directories created by tests are cleaned up even if a test fails. Use unique paths per test to avoid conflicts during parallel execution.
- Run focused tests while iterating, then run `dotnet test <solution-path>` before handing off when feasible. Report any tests that could not be run.
