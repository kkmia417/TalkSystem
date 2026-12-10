# Performance and Limits

Talk System retains parsed dialogue in memory and validates complete scenario files. Runtime CSV parsing converts one record at a time; asynchronous loaders distribute parsing and validation across frames.

## Representative Fixtures

Use these fixture sizes when evaluating future changes:

| Fixture | Rows | Intended use |
| --- | ---: | --- |
| Small sample | 50 | Package samples, tutorials, and smoke tests |
| VN chapter | 1,000 | A normal authored chapter or route segment |
| Large stress case | 5,000 | Regression guard for single-file projects before splitting content |

The EditMode test `ValidateCsv_LargeLinearFixture_CompletesWithStableCounts` generates a 5,000-row linear CSV and validates that it completes without validation errors or false unreachable rows. The test logs elapsed time but does not assert a timing threshold, so CI is not flaky.

The asynchronous loading tests also cover 10,000 rows and a 2 MiB quoted cell. They verify incremental completion, synchronous-result parity, and file release on cancellation. Their CPU timings exclude the real game's frame waits and are not loading-time guarantees.

## Measured Baseline

Measured on the current repository with Unity 6000.0.40f1 project files and `dotnet build TalkSystem.sln` succeeding with 0 warnings:

| Operation | Fixture | Baseline behavior |
| --- | --- | --- |
| Repository load | 50 rows | Immediate in editor use |
| Repository load | 1,000 rows | Suitable for chapter-sized files |
| Validation | 5,000 linear rows | Covered by regression test; expected to remain comfortably interactive on development machines |
| Graph editor load | 1,000 rows | Acceptable for chapter-sized authoring; prefer splitting larger projects by chapter or route |
| Save/restore | Single slot | Constant relative to current dialogue state plus registered save contributors |

Exact timings vary by Unity editor state and machine load. Use the regression test output for local measurements when changing parsing, validation, or graph mapping code.

## Accepted Limits

- Keep one CSV file around a chapter or route segment when authors need graph editing.
- For projects above roughly 5,000 rows, split content into multiple CSV files and compose repositories at runtime with `CompositeDialogueRepository`.
- Save data stores the current line, history, choices, progress markers, and registered contributor state. It does not snapshot whole scenario files.
- Startup remains synchronous by default for compatibility. Enable `DialogueManager.Load Csv Asynchronously` or use `TextAssetDialogueRepositoryLoader` to distribute work across frames. `FileDialogueRepositoryLoader` streams local files without retaining the full source; Addressables acquisition remains project code. See [Runtime API](runtime-api.md#async-loading-and-large-projects).

## Tradeoffs

Asynchronous loaders use a soft CPU budget, not a hard frame-time bound. Text extraction, individual cell conversion, I/O, and garbage collection may exceed that budget. The final dataset and validation messages still consume memory proportional to scenario size, so split content by chapter when needed.
