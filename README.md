# Scenario Engine

Scenario Engine is a Unity package that plays dialogue and story scenarios. You write scenarios as `.scn` text files or as `SoScenario` assets, and a `ScenarioRunner` plays them: dialogue lines, choices, variables and expressions, branches, a character stage, and save and restore. The editor side has a Scenario Editor window, Logic Preview, a debug window and validation that runs before Play Mode and builds.

The package is developed for the author's own and client projects. It comes with no support.

## Requirements

- Unity 6000.6 or later
- [UniTask](https://github.com/Cysharp/UniTask), added to the project manifest by git URL
- `com.unity.nuget.newtonsoft-json` 3.2.2, resolved from the package manifest

The package has no runtime UI. Your game supplies the dialogue box, the choice list and the name field.

## Installation

Add both lines to `Packages/manifest.json`:

```json
"com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask",
"scenarioengine": "https://github.com/tarragonfly/ScenarioEngine.git?path=Packages/scenarioengine#0.2.0"
```

UPM doesn't resolve git dependencies from a package manifest, so UniTask needs its own line. For local work on a clone of this repository, use a `file:` path relative to `Packages/`, for example `"scenarioengine": "file:../../ScenarioEngine/Packages/scenarioengine"`.

## Project setup

Open **Tools > Scenario Engine > Configuration** and set the paths, or keep the defaults:

| Setting | Default |
|---|---|
| SoScenario root | `Assets/Scenarios/SoScenarios` |
| Text scenario root | `Assets/Scenarios/Text` |
| Scenario database | `Assets/Scenarios/Database/_ScenarioDatabase.asset` |
| Blackboard preset | `Assets/Scenarios/Database/_DefaultBlackboardPreset.asset` |
| Characters asset | `Assets/Scenarios/Characters.asset` |
| Runner Prefab (Logic Preview) | empty: the preview adds a runner with no command preparer |
| Panel Settings (Logic Preview) | empty: the panel settings that come with the package |

The settings are saved to `ProjectSettings/ScenarioEngineSettings.asset`. Create the two folders, the characters asset (the Configuration window has a button for it), a `ScenarioBlackboardPreset` and an empty `ScenarioDatabase` at those paths, then run **Tools > Scenario Engine > Validate All Scenarios**. Validation fills the database.

Once the project has the settings file or a database at the configured path, entering Play Mode runs full validation and updates the database, and errors block Play Mode. A build fails on validation errors. A project with neither is not validated.

## Scene wiring

| Component | What to set |
|---|---|
| `ScenarioRunner` | Database, Default Preset |
| `ScenarioStarter` | Entry Scenario (a `SoScenario`), Runner, Play On Start. Turn Play On Start off when the game calls `PlayEntryScenarioAsync` itself. |
| `CharacterStage` | Runner, and a Transform for every stage slot in the characters asset |
| Your dialogue component | Sets the runner's callbacks, below |

The runner asks the game for UI through three callbacks:

| Property | Type |
|---|---|
| `OnDialogueRequested` | `Func<CharacterProfile, string, string, CancellationToken, UniTask>`: speaker, shown name, shown line |
| `OnChoiceRequested` | `Func<List<ResolvedChoice>, CancellationToken, UniTask<int>>`: returns the picked index |
| `OnTextInputRequested` | `Func<string, CancellationToken, UniTask<string>>`: default text in, typed text out |
Each callback finishes when the player has read the line, picked a choice or confirmed the text. Clear them in `OnDisable`. `ScenarioStarter` waits up to Dialogue Handler Wait Seconds for `OnDialogueRequested` before it plays the entry scenario.

Character looks are prefabs with a `CharacterLook` component, set as Look Prefab on a character record. `AnimatorCharacterLook` is included for Animator-based models. Derive from `CharacterLook` for anything else.

## Writing .scn files

A `.scn` file imports as a `TextAsset`. Its file name without the extension is the scenario ID. IDs are unique across text and asset scenarios, case-insensitively.

| Line | Command |
|---|---|
| `NAR: The door is locked.` | Dialogue line. The speaker ID before the colon is a character in the characters asset. |
| `// comment` or `# comment` | Comment |
| `@set Gold+=10; HasKey=true; Route='market'` | Variable writes (`=` `?=` `+=` `-=` `++` `--`) |
| `@choice label:"Open it" target:Inside if:"HasKey" set:"Opened=true"` | Consecutive `@choice` lines form one choice. The picked option jumps to its target. With `nest:true` on the first line, the target plays and the scenario continues after the choice |
| `@branch if:"Gold >= 10" true:Rich false:Poor` | Jump to one of two scenarios |
| `@nestbranch if:"HasKey" true:Inside false:Outside` | Play one of two scenarios and come back |
| `@goto Market` / `@nest Market` | Jump to a scenario / play it and come back |
| `@input PlayerName default:"Alex"` | Ask for text and store it in a String variable |
| `@char GUIDE pose:Happy at:Left time:0.5 wait:true` | Show, move or pose a character on the stage |
| `@hidechar GUIDE time:0.5` | Fade a character out |
| `@delay 1.5` | Wait |
| `@setgo Door active:false` | Turn a scene object on or off by name |
| `@log "Reached the market"` | Write to the Console |

Add `targettype:SoScenario` to `@choice`, `@branch` and `@nestbranch` when the target is an asset scenario. Arguments are positional or `name:value`, and quoted values may contain spaces.

Dialogue lines, choice labels, choice reasons and character display names show `{expression}` values, such as `{PlayerName}` or `{Price - Gold}`. `{{` and `}}` are literal braces. Variables are declared with their type and default value in the blackboard preset; a variable that only scenarios set gets its type from those writes.

## Game commands

A game command derives from `CommandBase` and gets a text keyword from `[ScenarioKeyword]`. It reaches game services through an `ICommandPreparer`, which the runner calls right before every command in every mode:

```csharp
[Serializable]
[ScenarioCommand("Audio/Play Sound")]
[ScenarioKeyword("sound")]
public sealed class CommandPlaySound : CommandBase
{
    [ScenarioKeywordAlias("clip", Order = 0, Required = true)]
    public string ClipId;

    [NonSerialized] private IAudio _audio;

    public void UseAudio(IAudio audio) => _audio = audio;

    public override UniTask ExecuteAsync(ScenarioRunner runner, CancellationToken ct)
    {
        if (_audio == null) Fail("no audio service.");
        else _audio.Play(ClipId);
        return UniTask.CompletedTask;
    }
}
```

Give the runner a preparer with `runner.SetCommandPreparer(preparer)`. Report a failure with `Fail(message)` instead of throwing; a thrown exception stops the runner. To validate a game command's values, or the game's scenes, register callbacks with `ScenarioBuildValidator.RegisterProjectValidationCallbacks` from an editor assembly.

Save restore starts each saved frame at its saved command and doesn't run the commands before it again. A command that changes the scene calls `runner.RecordSceneEffect` and overrides `ApplySavedSceneEffectAsync`, and restore applies the saved effect before it resumes. A command that nests a scenario overrides `ResumeSavedNestAsync`. `CaptureStateAsync` returns `NotSaveableNow` while a command without that override waits for a nested scenario.

## Saves and migration steps

`runner.CaptureStateAsync()` returns a `SequencerState` at a dialogue line or a choice. Store it with `state.ToJson()`, and read it back with `SequencerState.TryReadJson(json, out state, out error)` before you pass it to `runner.RestoreStateAsync(state)`. `TryReadJson` upgrades saves from earlier Scenario Engine releases. `RestoreStateAsync` rejects a `SequencerState` object from another release.

Each save records two release versions:

- `EngineVersion`: the Scenario Engine package version that wrote it, `ScenarioEngineRelease.Version`.
- `GameVersion`: `runner.GameVersion`, which is `Application.version` unless game code sets it. It has to be numbers separated by dots, like `1.4.2`. Versions compare number by number: `1.10` comes after `1.9`, and `1.2` equals `1.2.0`. `CaptureStateAsync` returns `NotSaveableNow` for any other version.

Register a migration step for each game release that changes what saves hold:

```csharp
runner.AddSaveMigration("1.3", isCompatible: true, save => save.RenameVariable("Gold", "Coins"));
runner.AddSaveMigration("1.4", isCompatible: false, save =>
{
    save.MapScenarioId("SideQuest", "MainQuest");
    save.Blackboard.SetInt("Coins", save.Blackboard.GetInt("Coins") * 10);
});
```

Restore runs the steps after the save's game version, up to the current one, in version order. They run after the engine format upgrades and after the renames recorded by the rename tool are replayed. `MapScenarioId` takes scenario IDs as they are after those renames. A release that doesn't change what saves hold needs no step.

- `save.Blackboard` holds the saved variables with their written flags. `save.SavedGameVersion` is the version the save was written with.
- `RenameVariable` keeps the variable's written flag.
- `MapScenarioId` moves saved positions, invocation counts, the choice history and a completed pick to the new scenario ID. A saved frame whose new ID already has a frame in the saved call stack counts as a removed scenario, and restore resumes its caller after the nest command.
- A step that throws fails the restore. `AddSaveMigration` throws for a version that isn't a release version or already has a step.

Mark a step compatible when the release before it can still load saves made after it, for example when the step only adds variables. Mark it breaking otherwise. A save records the newest breaking step up to its game version as `OldestGameVersionThatLoads`, and the newest breaking engine format change as `OldestEngineVersionThatLoads`. Both are empty when there's no breaking step.

A save from a newer game version loads in an older game when the older game's version is at least the save's `OldestGameVersionThatLoads`. Otherwise the restore fails and the message names the version the save needs. When it loads:

- written variables that the older game doesn't declare keep their saved values, and the next save writes them back;
- scene effects of command types that the older game doesn't have stay in the next save;
- the next save keeps the newer game version and its `OldestGameVersionThatLoads` until the runner's blackboard is cleared, for example with `ResetBlackboard` for a new game.

A save from a newer Scenario Engine release loads the same way against `OldestEngineVersionThatLoads`, and `TryReadJson` ignores fields this release doesn't know. Saves from 0.2.0 and earlier have no `EngineVersion` and are rejected.

## Sample

**Basic Dialogue** imports from the Package Manager window, under Samples. It has one scene with a UI Toolkit dialogue box, choices and a name field, a stage with one placeholder character, the text scenario `BasicDialogue.scn`, the asset scenarios `SampleStart` and `SampleEnding`, and `CommandTintBackground`, a command that reaches a scene service through `SampleCommandPreparer`.

The sample scene plays from its own database. To open its scenarios in the Scenario Editor or Logic Preview, point the Configuration window's paths at the imported sample's `Scenarios` folder.

## Tests

Add the package to `testables` in `Packages/manifest.json` to run its tests in your project. The editor tests also need `com.unity.ui.test-framework`.

```json
"testables": [ "scenarioengine" ]
```

`ScenarioEngine.Testing` has helpers for a game's own tests: `InlineScenario`, `CallbackCommand`, `PreviewSetupStopCommand`, `TestCharacterCasts`, `EmptyCommandPreparer` and `RecordingCharacterLook`. Reference it from a test assembly; it compiles only with `UNITY_INCLUDE_TESTS`.

## Known limits

- A save is captured only at a dialogue line or a choice.
- Restore finds a saved position after text edits and inserted, removed or reordered commands, and lists the frames it moved in `ScenarioRunResult.MovedFrames`. A scenario that repeats the same lines in the same order more than 3 commands apart can restore to the wrong repeat.
- Saves follow scenarios renamed with the Scenario Editor's rename tool. A rename made outside it isn't followed.
- No game has shipped with save and restore yet.
- A save records the last released package version until `package.json` and `ScenarioEngineRelease.Version` are raised for a release. Save format changes made between releases have no upgrade step.
- Unity doesn't read a `link.xml` from a package folder. IL2CPP builds with code stripping need the command types preserved from the game's own `link.xml`.
- Logic Preview runs game commands only with a Runner Prefab that has a command preparer.

## Repository layout

| Path | Contents |
|---|---|
| `Packages/scenarioengine` | The package |
| `Assets/Basic Dialogue` | The sample, copied to `Samples~` by `Tools/Copy-Sample.ps1` |
| `Assets/WorkspaceBench` | Stress scenarios and timing for the editor, not part of the package |
| `Tools/Test-Package.ps1` | Runs the EditMode tests in batch mode and fails when `Samples~` is out of date |

## License

MIT. See [LICENSE](LICENSE).