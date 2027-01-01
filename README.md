# Scenario Engine

Scenario Engine is a Unity package that plays dialogue and story scenarios. You write scenarios as `.scn` text files or as `SoScenario` assets, and a `ScenarioRunner` plays them: dialogue lines, choices, variables and expressions, branches, a character stage, voice clips, and save and restore. The editor side has a Scenario Editor window, Logic Preview, a debug window and validation that runs before Play Mode and builds.

The package is developed for the author's own and client projects. It comes with no support.

## Requirements

- Unity 6000.6 or later
- [UniTask](https://github.com/Cysharp/UniTask), added to the project manifest by git URL
- `com.unity.nuget.newtonsoft-json` 3.2.2 and `com.unity.modules.audio`, resolved from the package manifest

The package has no runtime UI. Your game supplies the dialogue box, the choice list and the name field.

## Installation

Add both lines to `Packages/manifest.json`:

```json
"com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask",
"scenarioengine": "https://github.com/tarragonfly/ScenarioEngine.git?path=Packages/scenarioengine#0.5.0"
```

UPM doesn't resolve git dependencies from a package manifest, so UniTask needs its own line. For local work on a clone of this repository, use a `file:` path relative to `Packages/`, for example `"scenarioengine": "file:../../ScenarioEngine/Packages/scenarioengine"`.

## Project setup

Open **Tools > Scenario Engine > Configuration** and set the paths and Play Mode Validation, or keep the defaults:

| Setting | Default |
|---|---|
| SoScenario root | `Assets/Scenarios/SoScenarios` |
| Text scenario root | `Assets/Scenarios/Text` |
| Scenario database | `Assets/Scenarios/Database/_ScenarioDatabase.asset` |
| Blackboard preset | `Assets/Scenarios/Database/_DefaultBlackboardPreset.asset` |
| Characters asset | `Assets/Scenarios/Characters.asset` |
| Runner Prefab (Logic Preview) | empty: the preview adds a runner with no command preparer |
| Panel Settings (Logic Preview) | empty: the panel settings that come with the package |
| Play Mode Validation | Block on errors |

The settings are saved to `ProjectSettings/ScenarioEngineSettings.asset`. Create the two folders, the characters asset (the Configuration window has a button for it), a `ScenarioBlackboardPreset` and an empty `ScenarioDatabase` at those paths, then run **Tools > Scenario Engine > Validate All Scenarios**. Validation fills the database.

Once the project has the settings file or a database at the configured path, entering Play Mode runs full validation and updates the database. Play Mode Validation sets what happens when validation reports errors:

| Value | At Play Mode entry |
|---|---|
| Block on errors | Logs the errors and blocks Play Mode. The database isn't updated. |
| Log errors and enter | Logs the errors and a warning, then enters Play Mode. The database isn't updated. |
| Skip | Enters Play Mode without validating. The database stays as last written. |

A build fails on validation errors with every value. A project with neither the settings file nor a database is not validated.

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
| `OnDialogueRequested` | `Func<ScenarioDialogueRequest, CancellationToken, UniTask>`: the request has `Speaker`, the shown `SpeakerName` and `Line`, and the line's `ScenarioId`, `LineId` and unfilled `SourceLine` |
| `OnChoiceRequested` | `Func<List<ResolvedChoice>, CancellationToken, UniTask<int>>`: returns the picked index |
| `OnTextInputRequested` | `Func<string, CancellationToken, UniTask<string>>`: default text in, typed text out |
Each callback finishes when the player has read the line, picked a choice or confirmed the text. Clear them in `OnDisable`. `ScenarioStarter` waits up to Dialogue Handler Wait Seconds for `OnDialogueRequested` before it plays the entry scenario.

Character looks are prefabs with a `CharacterLook` component, set as Look Prefab on a character record. `AnimatorCharacterLook` is included for Animator-based models. Derive from `CharacterLook` for anything else.

### Poses

A character record's Pose IDs list the poses scripts can name in `@char ID pose:`, such as `sit` and `wave`. Each look maps an ID its own way: `AnimatorCharacterLook` to an Animator state, layer and blend time, and the sample's `SpriteCharacterLook` to a sprite and tint. The Name field of a look's pose entry has a dropdown with the IDs of the records that use the look prefab, and still takes typed text. The Scenario Editor's text completion lists the character's poses after `pose:`.

A record with no Pose IDs takes its poses from the names of the look prefab's entries, as in 0.3.0.

| Code | Reported for |
|---|---|
| `SCN-CHARACTER-POSE-ID` | A pose ID that isn't a letter followed by letters, digits or `_`, or that is listed twice |
| `SCN-CHARACTER-POSE-UNMAPPED` | A pose ID the look prefab has no entry for |
| `SCN-STAGE-POSE` | A script's `pose:` that isn't one of the character's poses |

`@char` fails at runtime for a pose that isn't one of the character's Pose IDs or that the look prefab has no entry for.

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
| `@voice IntroGUIDE3` | Voice clip for the next line, `none` for a silent line, or `keep:true` for a voice under the following lines. See [Voice](#voice) |

Add `targettype:SoScenario` to `@choice`, `@branch` and `@nestbranch` when the target is an asset scenario. Arguments are positional or `name:value`, and quoted values may contain spaces.

Dialogue lines, choice labels, choice reasons and character display names show `{expression}` values, such as `{PlayerName}` or `{Price - Gold}`. `{{` and `}}` are literal braces. Variables are declared with their type and default value in the blackboard preset; a variable that only scenarios set gets its type from those writes.

### Loops

`@goto`, `@branch` and `@choice` can jump back to a scenario the run already played. The run keeps its variables and stage on every pass, and a save from any pass restores. A question menu is two scenarios that jump to each other, with `Goodbye` as the exit:

`Questions.scn`:

```
GUIDE: What do you want to know?
@choice label:"Where are we?" target:AboutThePlace
@choice label:"Nothing else" target:Goodbye
```

`AboutThePlace.scn`:

```
GUIDE: This is the harbor.
@goto Questions
```

- A cycle that contains a nest (`@nest`, `@nestbranch`, `@choice` with `nest:true`, or an asset scenario's nest and play-text commands) is the validation error `SCN-CYCLE`. A scenario that nests itself is one, and so is a nested scenario that jumps back to its caller with `@goto`. End a nested scenario without a jump to return to its caller.
- Max Go Tos Between Player Waits on the `ScenarioRunner` (default 10000) limits how many jumps a run takes in a row without waiting for the player. One more jump fails the run with a message that names the scenario and the limit. Every 50 jumps without a wait, the run continues in the next frame. `StopScenario` ends such a loop before it reaches the limit.
- The count restarts at zero when the player answers a dialogue line, a choice or a text input. A choice or text input the player answers during fast-forward restarts it too. A line that is skipped or fast-forwarded doesn't, and neither does a callback that completes without waiting, Logic Preview setup or `@delay`. A game command that waits for the player, such as a shop screen, calls `scenarioRunner.RestartGoToCountAfterPlayerWait()` once the player has answered.

### Syntax highlighting in VS Code and Rider

The package has a TextMate grammar for `.scn` files in `Packages/scenarioengine/SyntaxHighlighting~/scn`. The folder is a VS Code extension, and Rider loads it as a TextMate bundle. In a project that installs the package by git URL, it is at `Library/PackageCache/scenarioengine@<hash>/SyntaxHighlighting~/scn`. Unity doesn't import folders that end in `~`, and the Project window doesn't list it.

The grammar highlights comments, speaker IDs, `@commands`, argument names, quoted values, numbers, `{placeholders}` and `|#ID|` line IDs. It marks nothing as an error. Validation runs in Unity.

VS Code:

1. Copy the `scn` folder into `%USERPROFILE%\.vscode\extensions`.
2. Restart VS Code. The status bar shows **Scenario Engine** as the language of a `.scn` file.

Rider:

1. Copy the `scn` folder to a path outside `Library`.
2. Open **Settings > Editor > TextMate Bundles**, press **+** and select the folder.

Copy the folder again after a package update.

## Translation

Set `ScenarioRunner.FindTranslatedText` to show dialogue lines, choice labels, choice reasons and speaker names in another language. The runner passes it the scenario ID, the text ID and the source text with its `{placeholders}` unfilled. It returns the translated text, and the runner fills the placeholders in it.

This example keeps one dictionary per language, keyed by scenario ID and text ID:

```csharp
private readonly Dictionary<string, Dictionary<(string ScenarioId, string TextId), string>> _textsByLanguage = new();
private string _language = "es";

private void OnEnable() => _runner.FindTranslatedText = FindTranslatedText;

private void OnDisable() => _runner.FindTranslatedText = null;

private string FindTranslatedText(string scenarioId, string textId, string sourceText)
{
    if (!_textsByLanguage.TryGetValue(_language, out Dictionary<(string ScenarioId, string TextId), string> texts)) return null;
    return texts.TryGetValue((scenarioId, textId), out string translated) ? translated : null;
}
```

| Text | Scenario ID | Text ID |
|---|---|---|
| Dialogue line | The line's scenario | `CommandTextDialogue.LineId`: the stable ID, or a content ID that starts with `~l.` |
| Choice label | The choice's scenario | `ChoiceEntry.LabelLineId`: the stable ID, or a content ID that starts with `~c.` |
| Reason of a disabled choice | The choice's scenario | `ChoiceEntry.UnavailableReasonLineId`: the stable ID, or a content ID that starts with `~r.` |
| Speaker name | Empty | `~n.` and the character ID, such as `~n.GUIDE`. `ScenarioTextIds.SpeakerNameId(characterId)` returns it. |

- The runner calls the lookup every time it shows a text. After a language switch, the next line shows in the new language. A restored save shows its line in the language the lookup returns at that time.
- The lookup isn't called for hidden choices or for the reason of an enabled choice.
- `ScenarioDialogueRequest` and `ResolvedChoice` have the `ScenarioId` and the text IDs the lookup got, for game code that looks a shown text up again.
- When the lookup returns null, an empty string or only whitespace, the source text is shown.
- A translation that can't be shown is replaced by the source text, and the run continues. This covers a placeholder that can't be parsed or evaluated, a variable that has no value and no known type and isn't in the source text (such as a misspelled name), an exception in the lookup, and a choice label that is empty after filling. The runner logs one error per text and run, with the text ID and the problem.
- A translated speaker name that is empty after filling shows the character ID.
- A source text that can't be filled fails the command, also when it has a translation.
- Saves, text IDs, voice keys and runner events use the source text. A save loads in any language.
- Logic Preview and Test From Selected Step show the source text.
- The default text of `@input` isn't translated.

### Text for translators

1. Run **Tools > Scenario Engine > Add Stable IDs** before the text goes to translators. Text without a stable ID has a content ID, a hash of the text, and editing the text changes it. Texts of one kind in a scenario that differ only inside their placeholders, such as `Hi {Hero}.` and `Hi {Rival}.`, share a content ID, and a table can hold only one translation for both.
2. Run **Tools > Scenario Engine > Export Production Reports**. `lines.csv` has one row per text:

| Column | Contents |
|---|---|
| `scenario` | The scenario ID the lookup gets. Empty for speaker names. |
| `line_id` | The text ID the lookup gets |
| `kind` | `Dialogue`, `ChoiceLabel`, `ChoiceReason` or `SpeakerName` |
| `speaker` | The character ID of a dialogue line or a speaker name |
| `text` | The source text to translate. Keep the `{placeholders}`. |
| `id_mode` | `Stable`, or `Content` for an ID that changes when the text is edited |

Key the translated table by `scenario` and `line_id` together. Add Stable IDs numbers the texts of each scenario from 1, and the same stable ID exists in other scenarios. After a scenario rename, change the scenario ID in the table too. The package has no import for translated files.

## Voice

A `ScenarioVoicePlayer` plays a voice clip for each dialogue line. A line gets its clip from a `@voice` command written before it, or from autovoicing, which keys a clip by scenario ID and line number.

### Setup

1. Create a voice library with **Assets > Create > Scenario Engine > Voice Library**. Set Voice Folder to the folder with your clips, such as `Assets/Voice`, and press Rebuild from Voice Folder.
2. Assign the library to the scenario database's Voices field.
3. Add `ScenarioVoicePlayer` to the runner object. Set Runner, and an `AudioMixerGroup` as Output.
4. Set the clips to the Streaming load type. Validation reports linked clips that don't stream, and the Voice Over window reimports them.

Test play in the Scenario Editor adds a voice player to its runner when the database has a voice library, and an `AudioListener` when no loaded scene has an enabled one.

### Keys

- A key is the clip's file name without the extension. A clip can sit in any subfolder of Voice Folder, and moving it doesn't change its key.
- Keys are unique across the project, compared case-insensitively, and use only `A-Z`, `a-z`, `0-9`, `_`, `.` and `-`.
- `none` and `stop` are reserved.
- After Relink all moved lines, an entry's key can differ from its clip's file name. Rebuild from Voice Folder keeps every key the library already links to a clip in the folder.

### @voice

| Form | Effect |
|---|---|
| `@voice IntroGUIDE3` | The next dialogue line plays clip `IntroGUIDE3` instead of its autovoice clip. This works with autovoicing off too. |
| `@voice none` | The next dialogue line is silent, also with autovoicing on. |
| `@voice Rain keep:true loop:true` | Plays `Rain` at once on the kept channel, under the following lines, until `@voice stop`, another kept voice or the end of the run. A kept clip that doesn't loop ends by itself. |
| `@voice stop` | Stops the kept voice. |
| `volume:0.6` | Sets the clip's volume from 0 to 1 on any form that plays a clip. |

A `@voice` binds the next dialogue line in the same scenario. A choice, go-to, branch or nest command before that line, or the end of the scenario, leaves it unbound. With two `@voice` commands before one line, the later one wins.

The Scenario Editor's key field lists the library's keys and accepts any typed key. **Add @voice Keys to This Scenario** in the Scenario Editor's menu, and Add @voice keys in the Voice Over window, write a `@voice` line above every line that needs voice and has no key. Suggested keys are `<ScenarioId><SPEAKER><n>`, such as `IntroGUIDE3`:

- `n` follows the nearest key above with the same scenario and speaker, or else comes before the nearest one below. A speaker with no key in the scenario starts at 1.
- Between two taken numbers, a letter is added: `11a`, then `11b`.
- A key counts as taken when a scenario uses it, the library has it, or a clip under Voice Folder has it as its file name.
- A scenario ID with characters outside the key characters gets no suggestion.

### Autovoicing

With Auto Voicing on in the voice library, a line without `@voice` plays the clip keyed `<ScenarioId>.<line>`: the source line in a text scenario, such as `BasicDialogue.12.wav` for line 12 of `BasicDialogue.scn`, and the step number in an asset scenario.

Line numbers move when lines are added above. Each library entry stores the speaker and text of the line it was linked for. When the line a key plays no longer matches, validation reports `SCN-VOICE-TEXT-CHANGED`, and Relink all moved lines in the Voice Over window moves the key to the line that matches, when exactly one line in the scenario matches and has no clip. Other moved keys, and keys a `@voice` command plays, are listed for review. Freeze autovoice keys writes `@voice <current key>` above every autovoiced line that has a clip, to switch a scenario to `@voice`. The keys and clips stay the same. The confirm dialog lists any autovoiced line below that would move onto another clip's key.

### Playback

- The voice starts before the line is shown. The line waits for the clip to load, up to Load Timeout Seconds on the player (10 by default, 0 for no limit), counted while the voice isn't paused. After that the line shows without voice, `ClipMissing` fires, and a clip that arrives later is released.
- The voice stops when the player continues, unless Stop On Advance is off. A line without a clip stops the previous line's voice and raises `ClipMissing`.
- Fast-forward plays nothing, and stops a line from waiting for a clip that is still loading.
- Restore plays the resumed line's voice, with the `@voice` before that line, and so does a run that starts at a line, such as Test From Selected Step. The kept voice is a scene effect in the save, and restore starts it again at the resumed line.
- A kept voice keeps playing across go-tos and nested scenarios. The end of the run stops everything.
- `PauseVoice` and `ResumeVoice` pause both channels. The clip timer also stops while `AudioListener.pause` is set.
- `WaitForLineVoiceAsync(ct)` completes when the line's clip has played, for a game's auto mode.
- `PlayAsync(key, speakerId, ct)` plays a key on the line channel, for a backlog.
- `SetSpeakerVolume(speakerId, volume)` sets a speaker's volume in memory, keyed by `CharacterProfile.Id`. Save it in the game's settings.
- `LineVoiceStarted`, `LineVoiceFinished`, `KeptVoiceStarted`, `KeptVoiceFinished` and `ClipMissing` report each key.

### Lip sync

`SpeakingChanged(speakerId, speaking)` reports `true` when a line's voice starts and `false` when it ends or is stopped, once for every `true`. The player also calls `CharacterStage.SetSpeaking`, which calls `CharacterLook.SetSpeaking` on the shown character. `CharacterLook.IsSpeaking` holds that state, and a subclass reacts to a change in `OnSpeakingChanged`. `AnimatorCharacterLook` sets the Animator bool named in its Speaking Parameter field. Unvoiced lines and the kept channel raise nothing; call `CharacterStage.SetSpeaking` from game code for mouth movement on unvoiced lines.

Every frame, the stage sets `CharacterLook.VoiceLoudness` on the shown character whose line voice plays. The value is the RMS of the line `AudioSource`'s output divided by the source's volume, from 0 to 1, and it is 0 while the character isn't speaking. `ScenarioVoicePlayer.MeasureLineVoiceLoudness()` returns the same measurement, and `CurrentLineSpeakerId` names the speaker.

`BlendShapeFace` goes on the look prefab next to its `CharacterLook`. It writes blend shape weights on its Face Renderer in `LateUpdate`, after the Animator:

- Mouth Open Shape follows the loudness, from weight 0 at Closed Mouth Loudness to Open Mouth Weight at Open Mouth Loudness, smoothed over Mouth Smoothing Seconds. Leave it empty for a character without a mouth.
- Flat Mouth Shape names a blend shape of the open mouth flattened to a line. Set it on a face whose Mouth Open Shape swaps mouth drawings and shows no mouth at a partial weight. The open mouth then blends between the two shapes by the smoothed loudness: at height `h` from 0 to 1, Mouth Open Shape is at `h` times Open Mouth Weight and Flat Mouth Shape at the rest of Open Mouth Weight. Below Smallest Open Mouth Height the mouth is closed and both shapes are at 0.
- With Blinks on, the Blink Shapes close and open over Blink Seconds, every Shortest to Longest Seconds Between Blinks. Double Blink Chance is the chance of a second blink right after. Leave Blinks off when the pose animations blink.

The Configuration window and validation list a missing Face Renderer and blend shapes the mesh doesn't have as problems of the character's look.

### Clips from Addressables

Implement `IVoiceClipLoader` (`LoadAsync(key, ct)` returns null when there's no clip, `Release(key)`), pass it to `ScenarioVoicePlayer.SetClipLoader`, and turn on Clips Come From A Game Loader in the voice library. Validation and the tools then skip the clip lookups. A game whose loader is slow preloads a scenario's keys itself. `LoadAsync` may finish on any thread; the player continues on the main thread. The player calls `Release(key)` once for every `LoadAsync` call that returned a clip, also when the clip never played because the line was stopped or the run was cancelled during the load.

### Validation

| Code | Severity | Reported when |
|---|---|---|
| `SCN-VOICE-KEY-UNKNOWN` | Warning | A `@voice` key has no library entry. |
| `SCN-VOICE-KEY-INVALID` | Error | A library key or `@voice` key uses other characters than the key characters. |
| `SCN-VOICE-RESERVED-KEY` | Error | A library key is `none` or `stop`. |
| `SCN-VOICE-DUPLICATE-KEY` | Error | Two library entries share a key, or two clips under Voice Folder share a file name. |
| `SCN-VOICE-NO-LINE` | Warning | A `@voice` has no line to bind. |
| `SCN-VOICE-STACKED` | Warning | Two `@voice` commands bind one line. |
| `SCN-VOICE-FORM` | Warning | `keep` or `loop` on `none` or `stop`, or `loop:true` without `keep:true`. |
| `SCN-VOICE-VOLUME` | Warning | `volume` is outside 0 to 1. The runtime clamps it. |
| `SCN-VOICE-SCENARIO-NAME` | Error | A line without `@voice` uses an autovoice key, and the scenario ID can't be part of a key. |
| `SCN-VOICE-LINE-NUMBER` | Warning | Autovoicing is on and a library key names a line of an existing scenario that isn't a dialogue line, or has a line number with leading zeros, such as `Act.01`, which autovoicing never builds. |
| `SCN-VOICE-SCENARIO-UNKNOWN` | Warning | A library key reads as an autovoice key of a scenario that doesn't exist. |
| `SCN-VOICE-TEXT-CHANGED` | Warning | A line plays a clip that was linked for other text or another speaker. |
| `SCN-VOICE-LOAD-TYPE` | Warning | Linked clips don't use the Streaming load type. |

`SCN-VOICE-LINE-NUMBER` and `SCN-VOICE-SCENARIO-UNKNOWN` skip keys that a `@voice` uses. With Clips Come From A Game Loader on, `SCN-VOICE-KEY-UNKNOWN`, `SCN-VOICE-LINE-NUMBER`, `SCN-VOICE-SCENARIO-UNKNOWN` and `SCN-VOICE-LOAD-TYPE` are skipped. Lines without a clip aren't diagnostics.

### Tools

- **Tools > Scenario Engine > Voice Over** scans every scenario and clip. Its tabs list missing clips and lines whose text changed, new clips not linked yet, clips nothing plays, and coverage per scenario and speaker. It plays clips, links them to keys with Undo, links every key to the one new clip with the same file name, remembers a line's current text, rebuilds the library from Voice Folder and reimports clips with the Streaming load type. Edits that read the scan's lines are refused once scenarios or clips changed after the scan, and while validation can't list every scenario or a scenario fails to parse; rescan first. Linking a clip to a key that already plays another clip asks before it replaces it.
- **Export recording script (CSV)** in the Voice Over window writes `Character,Scenario,Line,Key,Status,Text` for the lines the current filters show that need recording: `New line` (with the suggested key), `No clip` and `Text changed`. It refuses a path inside `Assets`.
- **Tools > Scenario Engine > Export Production Reports** writes `voice.csv`, with every dialogue line and kept voice, its key, voicing and status.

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

It also records the entries of the scenario database's rename log in `SeenRenames`. Restore follows only the log entries that the save hasn't seen, and rejects a save that has seen a rename the log doesn't have.

Register a migration step for each game release that changes what saves hold:

```csharp
runner.AddSaveMigration("1.3", isCompatible: true, save => save.RenameVariable("Gold", "Coins"));
runner.AddSaveMigration("1.4", isCompatible: false, save =>
{
    save.MapScenarioId("SideQuest", "MainQuest");
    save.Blackboard.SetInt("Coins", save.Blackboard.GetInt("Coins") * 10);
});
```

Restore runs the steps after the save's game version, up to the current one, in version order. They run after the engine format upgrades and after restore has followed the renames the save hasn't seen. `MapScenarioId` takes scenario IDs as they are after those renames. A release that doesn't change what saves hold needs no step.

- `save.Blackboard` holds the saved variables with their written flags. `save.SavedGameVersion` is the version the save was written with.
- `RenameVariable` keeps the variable's written flag.
- `MapScenarioId` moves saved positions, invocation counts, the choice history and a completed pick to the new scenario ID. A saved frame whose new ID already has a frame in the saved call stack counts as a removed scenario, and restore resumes its caller after the nest command.
- A step that throws fails the restore. `AddSaveMigration` throws for a version that isn't a release version or already has a step.

Mark a step compatible when the release before it can still load saves made after it, for example when the step only adds variables. Mark it breaking otherwise. A save records the newest breaking step up to its game version as `OldestGameVersionThatLoads`, and the newest breaking engine format change as `OldestEngineVersionThatLoads`. Both are empty when there's no breaking step.

A save from a newer game version loads in an older game when the older game's version is at least the save's `OldestGameVersionThatLoads`. Otherwise the restore fails and the message names the version the save needs. When it loads:

- written variables that the older game doesn't declare keep their saved values, and the next save writes them back;
- scene effects of command types that the older game doesn't have stay in the next save;
- the next save keeps the newer game version and its `OldestGameVersionThatLoads` until the runner's blackboard is cleared, for example with `ResetBlackboard` for a new game.

A save from a newer Scenario Engine release loads the same way against `OldestEngineVersionThatLoads`, and `TryReadJson` ignores fields this release doesn't know. Saves from 0.5.0 and earlier don't load. `TryReadJson` rejects those from 0.2.0 and earlier, which have no `EngineVersion`, and `RestoreStateAsync` rejects the later ones, which have no `SeenRenames`.

`SequencerState.DecisionHistory` and `ScenarioRunner.DecisionHistory` hold the latest pick of each choice command, the newest pick last. `VisitOrdinal` is the number of earlier picks at the same command. Subscribe to `ScenarioRunner.OnDecisionRecorded`, which fires for every pick, to record the whole sequence. The history doesn't say which options of a menu the player already picked on earlier passes. For that, set a variable on the option, such as `set:"AskedAboutThePlace=true"`.

## Working in a team

| File | Commit | Notes |
|---|---|---|
| Scenario database | Yes | Holds the database identity and the rename log that saves depend on. Commit it together with a scenario rename. |
| `ProjectSettings/ScenarioEngineSettings.asset` | Yes | Configuration window settings |
| `ProjectSettings/ScenarioTextIdAllocations.json` | Yes | Reserves the numeric stable IDs. Commit it with the scenarios that use them. In a merge conflict, keep every GUID from both sides, with the higher number when both have it. |
| `ProjectSettings/ScenarioRenameRecovery.json` | No | Exists while a rename is interrupted. Validation reports `SCN-RENAME-RECOVERY` and doesn't update the database. Run **Tools > Scenario Engine > Recover Interrupted Rename** before you commit. |
| `UserSettings/ScenarioEngine/Recovery` | No | Per-user recovery copies of unsaved text. Unity's standard `.gitignore` covers `UserSettings/`. |

Add these lines to `.gitignore`. The `~` patterns match temporary and backup files that an interrupted write can leave next to its target.

```
/ProjectSettings/ScenarioRenameRecovery.json
*.tmp~
*.tmp~.bak~
```

- The voice library, the characters asset and the blackboard preset are one asset each for the whole team. Two people editing one of them at the same time get a merge conflict in a YAML file.
- Play Mode Validation is saved in `ProjectSettings/ScenarioEngineSettings.asset` and applies to the whole team. With Block on errors, a validation error in any scenario blocks Play Mode for everyone who has that error in their checkout.

### Validation in CI

Without an open Editor, validation runs only in Unity's batch mode. Run it from the project folder, with the project closed in the Editor and without `-quit`:

```
Unity -batchmode -projectPath . -executeMethod ScenarioEngine.Editor.ScenarioBuildValidator.ValidateFromCommandLine -logFile -
```

It exits with 0 when validation reports no errors, and with 1 when it reports errors or throws. The report goes to `Logs/scenario-diagnostics.json`, or to the path after `-scenarioDiagnostics`. The run repairs duplicated stable IDs and updates the database, and a stale committed database passes. To fail on one, run `git diff --exit-code -- Assets/Scenarios ProjectSettings/ScenarioTextIdAllocations.json` after it (default paths).

### Merging the scenario database

1. In the database's YAML, take either side for `_soScenarios`, `_textScenarios`, `_scenarioAssetGuids`, `InferredVariables` and `Characters`. Validation regenerates them.
2. Keep the `Voices` value that points to your voice library. Validation doesn't set it.
3. Keep the `_databaseIdentity` of your released builds. Restore rejects every save made with another value. Don't resolve the conflict by recreating the asset, which gets a new identity.
4. Merge `_renamedScenarios` by hand. Restore rejects a save that has seen an entry the log no longer has.
   - Keep every entry from both sides, with its own `OldId` and `NewId`. When two entries share one of these lines, Git puts the conflict markers inside the entry, and accepting both sides merges the two entries into one.
   - Add a rename that both branches made only once.
   - Order matters only between entries that share an ID. Keep each branch's own entries in their order. When entries of both branches name the same ID, don't sort them by date: put all entries of one branch that name it before those of the other. The branch whose scenario has that ID after the merge goes last.
   - If one branch renamed a scenario and the other branch gave its old ID to another scenario, put the entry with that ID as `OldId` first.
   - If both branches gave the same ID to different scenarios, give one of the two another ID. Put its entry first, then a new entry from the shared ID to its other ID, then the entry of the scenario that keeps the shared ID.
     - If one of the two was created with the shared ID, give that one the other ID. It has only the new entry, which goes first.
     - If both were created with the shared ID, saves from the branch whose scenario keeps it count that scenario as removed.
   - If both branches renamed the same scenario, choose the ID to keep and point the other branch's references at it. Put the other branch's entry first, then a new entry that renames the scenario back to its old ID, then the entry with the ID you keep. Saves from both branches load, and so do saves from before both renames. For `Intro`, renamed to `Prologue` in one branch and to `Opening` in the other, with `Opening` as the ID to keep:

     ```yaml
     _renamedScenarios:
     - OldId: Intro
       NewId: Prologue
     - OldId: Prologue
       NewId: Intro
     - OldId: Intro
       NewId: Opening
     ```

     If the other branch renamed the scenario more than once, put all its entries first and rename the scenario back from its last ID. If its last ID is the old ID, leave out the new entry.
5. Run **Tools > Scenario Engine > Validate All Scenarios**. Fix any errors and run it again: the database is updated only when validation passes.

## Sample

**Basic Dialogue** imports from the Package Manager window, under Samples. It has one scene with a UI Toolkit dialogue box, choices and a name field, a stage with one placeholder character whose Pose IDs `Idle` and `Happy` map to sprite tints, the text scenario `BasicDialogue.scn`, the asset scenarios `SampleStart` and `SampleEnding`, and `CommandTintBackground`, a command that reaches a scene service through `SampleCommandPreparer`.

The sample's voice library has autovoicing on and three short tone clips under `Voice`. Two lines play their clip through `@voice`, one through autovoicing as `BasicDialogue.5`, one is `@voice none`, and `NAR` is a never-voiced speaker. The runner object has a `ScenarioVoicePlayer`, and the Main Camera has an `AudioListener`. To use the Voice Over window on the imported sample, set the library's Voice Folder to the imported sample's `Voice` folder.

The sample scene plays from its own database. To open its scenarios in the Scenario Editor or Logic Preview, point the Configuration window's paths at the imported sample's `Scenarios` folder.

## Tests

Add the package to `testables` in `Packages/manifest.json` to run its tests in your project. The editor tests also need `com.unity.ui.test-framework`.

```json
"testables": [ "scenarioengine" ]
```

`ScenarioEngine.Testing` has helpers for a game's own tests: `InlineScenario`, `CallbackCommand`, `PreviewSetupStopCommand`, `TestCharacterCasts`, `EmptyCommandPreparer`, `RecordingCharacterLook` and `RecordingVoiceClipLoader`. Reference it from a test assembly; it compiles only with `UNITY_INCLUDE_TESTS`.

## Known limits

- A save is captured only at a dialogue line or a choice.
- Restore finds a saved position after text edits and inserted, removed or reordered commands, and lists the frames it moved in `ScenarioRunResult.MovedFrames`. A scenario that repeats the same lines in the same order more than 3 commands apart can restore to the wrong repeat.
- Saves follow scenarios renamed with the Scenario Editor's rename tool. A rename made outside it isn't followed.
- No game has shipped with save and restore yet.
- A save records the last released package version until `package.json` and `ScenarioEngineRelease.Version` are raised for a release. Save format changes made between releases have no upgrade step.
- `CommandBase` has `[RequireDerived]`: managed code stripping keeps every command type in an assembly the Unity linker processes, with its parameterless constructor and the fields its code references. This is tested in a Windows IL2CPP player at Managed Stripping Level High. A game preserves these itself, with `[Preserve]` or its own `link.xml`:
  - A `[ScenarioKeywordAlias]` field that no code references. The linker removes it at High, and the player then reports the argument as unknown.
  - Commands in an assembly that no scene and no other assembly references. The linker doesn't process such an assembly unless it has `[assembly: AlwaysLinkAssembly]`.
- Logic Preview runs game commands only with a Runner Prefab that has a command preparer.
- One `ScenarioRunner` plays from a `ScenarioDatabase` at a time. The database parses a text scenario once and a `SoScenario` asset holds its own commands, so every runner on the database runs the same command objects, and the runner keeps a command's error and its prepared services on the command. Two runners that play the same scenario at once, such as a bark over the main dialogue, aren't supported: a command that fails in one run fails the other run with the same message, and a command continues with the service the other runner's preparer set last.

## Repository layout

| Path | Contents |
|---|---|
| `Packages/scenarioengine` | The package |
| `Assets/Basic Dialogue` | The sample, copied to `Samples~` by `Tools/Copy-Sample.ps1` |
| `Assets/Basic Dialogue PlayMode Tests` | A PlayMode test that plays the sample to its choice, saves, restores the save and finishes the run, not part of the package |
| `Assets/WorkspaceBench` | Stress scenarios and timing for the editor, not part of the package |
| `Tools/Test-Package.ps1` | Runs the EditMode and PlayMode tests in batch mode and fails when `Samples~` is out of date. With `-Player` it also runs the PlayMode tests in a Windows IL2CPP player at Managed Stripping Level High |

## License

MIT. See [LICENSE](LICENSE).