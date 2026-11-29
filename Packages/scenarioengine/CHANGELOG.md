# Changelog

## Unreleased

- Content line IDs, used for text without a `|#ID|` marker, hash only the text. The speaker isn't part of the hash, and each `{...}` placeholder is hashed as `{}`. Escaped `{{` braces stay literal.
- Identical text in a scenario shares one content ID. Repeats no longer get `_2`, `_3` suffixes. Validation and `ScenarioTextIds.Validate` report duplicates for stable IDs only.
- Content IDs are a 64-bit FNV-1a hash of the UTF-8 text, written as 16 lowercase hex digits after `~l.` (dialogue), `~c.` (choice label) or `~r.` (unavailable reason), for example `~l.af63dc4c8601ec8c`. They replace the SHA-256 IDs with `auto_line_`, `auto_choice_label_` and `auto_choice_reason_` prefixes.
- Breaking: every content ID changes. Translation tables, clip mappings and other data keyed on the old IDs need to be rebuilt. Stable IDs don't change.
- Production reports use format version 5. `script.md` escapes `~`.
- Scenario content hashes (`ScenarioDatabase.GetContentHash`, Test From Selected Step revisions and the preview preset hash) serialize commands with Newtonsoft instead of `JsonUtility`. `UnityEngine.Object` references are written as type and name. `JsonUtility` wrote instance IDs, and those change between editor sessions and between the editor and a build. Asset scenarios with `CommandPlayTextScenario` or `CommandSetGameObject` got a new hash on every launch, and their saves failed to load. The hash covers serialized fields only. `[NonSerialized]` runtime state on a command isn't included.
- `ScenarioContentHash.CalculateForCommands` and `ScenarioContentHash.CalculateForPreset` return those hashes.
- Saved stage JSON (`SequencerState.StageJson`) uses Newtonsoft, like `BlackboardJson`. `ScenarioStage.LoadFromJson` still reads stage JSON written by `JsonUtility`.
- Breaking: `SequencerState.CurrentVersion` is 7. Every content hash changes, and saves from earlier versions are rejected.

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
