# Changelog

## Unreleased

- Every assembly of the package and the Basic Dialogue sample references `TarragonFly.Analyzers.Scope`. In a project with Tarragon.Fly() Unity Analyzers installed, the analyzer runs on these assemblies. It reports findings in the package code when `analyze_paths` includes the package's folder, and in an imported sample with the default `analyze_paths`. A project without the analyzer compiles them with no warning about the reference.
- Content line IDs, used for text without a `|#ID|` marker, hash only the text. The speaker isn't part of the hash, and each `{...}` placeholder is hashed as `{}`. Escaped `{{` braces stay literal.
- Identical text in a scenario shares one content ID. Repeats no longer get `_2`, `_3` suffixes. Validation and `ScenarioTextIds.Validate` report duplicates for stable IDs only.
- Content IDs are a 64-bit FNV-1a hash of the UTF-8 text, written as 16 lowercase hex digits after `~l.` (dialogue), `~c.` (choice label) or `~r.` (unavailable reason), for example `~l.af63dc4c8601ec8c`. They replace the SHA-256 IDs with `auto_line_`, `auto_choice_label_` and `auto_choice_reason_` prefixes.
- Breaking: every content ID changes. Translation tables, clip mappings and other data keyed on the old IDs need to be rebuilt. Stable IDs don't change.
- Production reports use format version 5. `script.md` escapes `~`.
- Scenario content hashes (`ScenarioDatabase.GetContentHash`, Test From Selected Step revisions and the preview preset hash) serialize commands with Newtonsoft instead of `JsonUtility`. `UnityEngine.Object` references are written as type and name. `JsonUtility` wrote instance IDs, and those change between editor sessions and between the editor and a build. Asset scenarios with `CommandPlayTextScenario` or `CommandSetGameObject` got a new hash on every launch, and their saves failed to load. The hash covers serialized fields only. `[NonSerialized]` runtime state on a command isn't included.
- `ScenarioContentHash.CalculateForCommands` and `ScenarioContentHash.CalculateForPreset` return those hashes.
- Saved stage JSON (`SequencerState.StageJson`) uses Newtonsoft, like `BlackboardJson`. `ScenarioStage.LoadFromJson` still reads stage JSON written by `JsonUtility`.
- Breaking: `SequencerState.CurrentVersion` is 7. Every content hash changes, and saves from earlier versions are rejected.
- Save restore starts each saved frame at its saved command. The commands before it don't run again, branch conditions included. A restore no longer fails when a variable changed after a branch, or when a scenario was nested both before and after a go-to.
- A nest command at a saved frame resumes the scenario named in the save through `CommandBase.ResumeSavedNestAsync(runner, scenarioId, ct)`. The command nests that scenario with `ExecuteNestedScenarioAsync`, which continues it from its saved frame, and then runs its own code after the child returns, as in normal play. The nest, nest branch, `@play` and `@choice nest:true` commands override it.
  - `CaptureStateAsync` returns `NotSaveableNow` while a command that doesn't override it waits for a nested scenario.
  - A saved scenario that is no longer one of the command's targets fails the restore. An override that nests a different scenario fails the restore before that scenario runs.
  - Nest branches and nesting choices look up the saved scenario by their target type, not by ID alone.
- Restore rejects a completed choice save whose pick isn't an option of the choice or doesn't match the recorded decision for that frame.
- `SequencerState.InvocationCounts` stores how many times each scenario started in the run. `SequencerState.PickedChoiceTargetId` stores the picked option's target for a save made right after a choice. Restore reads `DecisionHistory` only to confirm a completed choice's pick.
- Scene effects: a command that changes the scene calls `ScenarioRunner.RecordSceneEffect(command, key, data, baselineData, target)` and overrides `CommandBase.ApplySavedSceneEffectAsync`. `SequencerState.SceneEffects` keeps the latest effect per command type and key, with the baseline data from before its first change, and restore applies them before it resumes the saved frames.
  - Before it applies the save's effects, restore sets each effect the runner holds but the save doesn't have back to its baseline data. Loading an older save in the same scene undoes the changes made after that save. Effects are set back newest first by `SavedSceneEffect.FirstWrite`, the order of their first change, and each revert is validated against the object the effect was recorded on. An effect that can't be set back stays with the runner for the next restore, together with the older effects on the same key or object, and the editor and development builds log a warning. Saves leave out an effect that waits for its revert until gameplay writes that effect again.
  - An effect recorded with a `target` object, or reported with `ScenarioRunner.ReportSceneEffectApplied(command, key, target)` when a restore applies it, is removed once that object is destroyed. A new effect on a different object at the same key records that object's own baseline. A character look that is hidden and shown again doesn't inherit the effects of the previous look.
  - `CommandBase.FindSavedSceneEffectProblem(runner, key, data, recordedTarget)` returns why a saved effect can't be applied. Capture passes the object the effect was recorded on, and `CommandSetGameObject` leaves the effect out of that save when its path now points at another object. Restore calls it for every effect after the saved stage and blackboard are loaded and before any effect is applied, and fails when one has a problem. An effect that still fails while it is applied fails the restore before any saved line plays. Load the scenes and objects the effects target before you call `RestoreStateAsync`. `RecordSceneEffect` throws for a command that doesn't override `ApplySavedSceneEffectAsync`, and restore fails on a saved effect of such a command.
  - Cancellation is observed before and after each effect. An effect whose apply is cancelled doesn't replace the runner's earlier entry for the same key unless the command called `ReportSceneEffectApplied` first. The same holds for an apply or revert that fails after that call. Call it from `ApplySavedSceneEffectAsync` as soon as the scene has changed. After a failed or stopped restore, later saves keep only the effects that were applied and those of missing command types. `CaptureStateAsync` leaves an effect whose problem check fails or whose command can't be created or prepared out of that save, for example one whose target was destroyed, and the editor and development builds log a warning. The runner keeps the effect for later saves.
- `RestoreStateAsync` copies the save it is given, so changes to that object after the call don't reach the restore.
  - An effect whose command type no longer exists is skipped and stays in the next save. The editor and development builds log a warning.
  - `CommandSetGameObject` records the target's active state and its `SceneObjectPath`: the scene's asset path (its name for a scene that isn't saved), then each object name down to the target. The command fails without changing the target when the scene is loaded more than once or a same-named sibling shares any level of the path. Restore requires exactly one loaded scene with that path and exactly one match at every level. The Basic Dialogue sample's `@tint` records the background color.
  - In Play Mode, `CharacterStage` deactivates a look, moves it out of the stage and renames it before it destroys it. A look shown again by a restore in the same frame then has the only object at its path.
  - Scene effects carry across runs like the blackboard. `ScenarioRunOptions.ResetBlackboard` and `ScenarioRunner.ClearSceneEffects` clear them.
- Breaking: `ScenarioRestorePolicy`, `CommandBase.RestorePolicy`, `CommandBase.ExecuteStateRestoreAsync`, `ScenarioRunner.TryGetRestoredDecision`, the `SCN-RESTORE-POLICY` diagnostic and the `restorePolicy` parameter of the `CallbackCommand` test helper are removed. Remove the overrides from custom commands, and record a scene effect in any custom command whose effect has to survive a load.
- Breaking: `SequencerState.CurrentVersion` is 8. Saves from version 7 are rejected.
- Saves store no content hashes. `ScenarioFrame.ScenarioContentHash` and `ScenarioDecision.ScenarioContentHash` are removed, and an edited scenario no longer fails a restore by itself. `ScenarioDatabase.GetContentHash` stays for the editor's preview caches.
- Restore doesn't validate `DecisionHistory`. It stays in the save as a record for game code. A completed choice save still needs a recorded decision that matches its pick.
- `ScenarioDatabase.DatabaseIdentity` is a random ID. It no longer falls back to the asset name, so renaming the database asset keeps its saves. The database updater writes an ID once into a database that has none or still has the old `ScenarioDatabase` default. Reset in the Inspector keeps the ID and the recorded renames. The Basic Dialogue sample ships its database without an ID, so each project writes its own.
- The rename tool records each scenario rename in `ScenarioDatabase.RenamedScenarios`. Restore maps saved scenario IDs through `ScenarioDatabase.FindRenamedId`, so saves follow renamed text and asset scenarios. A rename made outside the tool isn't recorded. The rename backs up the database with the scenario files and restores it when the rename fails. When a scenario takes an ID that was renamed away, the updater removes that rename and logs a warning: saves made inside the old scenario then load the new one.
- Restore finds each saved position again after content edits, without IDs in the scenario files. Each `ScenarioFrame` stores `CommandFingerprint` and the fingerprints of the 3 commands before and after it (`FingerprintsBefore`, `FingerprintsAfter`). A fingerprint is the command type plus the content ID of a dialogue line, the label content IDs of a choice, or the target scenarios of a nest, go-to or branch command. Restore uses, in order:
  - the saved index, when the command there has the same fingerprint;
  - the only command in the scenario with that fingerprint, or among several, the one whose neighbors match the saved neighbors best, then the one nearest the saved index;
  - the command after the nearest of the 3 saved earlier commands that still exists. A typo fixed in the saved line lands on the edited line;
  - the scenario's first command.
- A frame that resumes away from its saved command no longer resumes the nested scenarios under it. When a saved scenario no longer exists, restore resumes the deepest scenario above it just after its nest command. When the root scenario no longer exists, `RestoreStateAsync` loads the saved blackboard and scene effects, sets back the effects the save doesn't have, and returns `ScenarioRunStatus.StartOver` without starting a scenario. Start a scenario to continue. A saved scene effect that can't be applied returns `Failed` instead.
- A completed choice save whose picked option is no longer offered asks the choice again.
- `ScenarioRunResult.MovedFrames` lists every saved frame that didn't resume at its saved command, with a `ScenarioFrameMoveReason`. The editor and development builds log each one.
- A nest command at a saved frame whose saved scenario is no longer one of its targets resumes after the nest command instead of failing the restore. Breaking: `CommandBase.FailSavedNestNotATarget(scenarioId)` is replaced by `SkipSavedNestedScenario(scenarioRunner, scenarioId)`. Call it from a custom `ResumeSavedNestAsync` override.
- Restore no longer rejects a save whose saved index is past the end of its scenario or whose active command is no longer a dialogue line or choice.
- The Scenario Editor's Test tab has Capture Save and Restore Save buttons. Capture a save while a test plays, edit and save the scenario, test again, and restore the save to see where it lands and which steps moved.
- Breaking: `SequencerState.CurrentVersion` is 9. Saves from version 8 are rejected.

## 0.2.0 - 2026-11-28

- `CommandChoice.NestsTarget`, written `nest:true` on the first `@choice` line of a group: the picked option's scenario plays, then the scenario continues after the choice. Save restore, Test From Selected Step, validation and the Scenario Editor choice card support it. Validation treats its targets as nest edges for the cycle and nesting depth rules.
- Save restore keeps a scenario's frame on the call stack while it replays the steps before its saved step. Nested scenarios replayed there count toward the nesting depth limit and cycle detection, as in normal play.

## 0.1.3 - 2026-11-28

- The runtime cache test for text IDs swaps the scenario entry with `Remove` and `Add` and needs no warning suppression.

## 0.1.2 - 2026-11-28

- The editor tests that swap in a temporary blackboard preset turn off the game's resource and binding validation callbacks while it is active, so a game's scene wiring rules don't fail them.

## 0.1.1 - 2026-11-28

- The package's test assemblies compile only when `scenarioengine` is listed in `testables`. In 0.1.0 they compiled in every project and failed without the test helpers.

## 0.1.0 - 2026-11-28

- First release as a standalone package: runtime `ScenarioEngine`, editor `ScenarioEngine.Editor`, test helpers `ScenarioEngine.Testing`.
- 18 commands: dialogue, choices, text input, variables, branches, go to and nest for text and asset scenarios, character stage show and hide, delay, scene object toggle and log.
- Inspector attributes with UI Toolkit drawers for command fields: dropdown, show and hide conditions, rows, foldouts, labels, read-only fields, info boxes and error messages.
- `ScenarioStarter` plays an entry scenario once the dialogue handler is set.
- Play Mode and build validation run only in a project with Scenario Engine settings or a scenario database.
- Basic Dialogue sample.
