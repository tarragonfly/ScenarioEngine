# Changelog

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
