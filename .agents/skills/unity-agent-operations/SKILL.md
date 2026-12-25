---
name: unity-agent-operations
description: How an agent opens, runs, inspects and verifies the Yu5h1Lib Unity projects in this workspace — which project uses which editor, the one-editor-per-project rule, batchmode commands and log locations, re-runnable DryRun/Apply editor scripts, unityMCP pitfalls, compile checks on both supported editors, and the route to every agent tool. Read before starting, running, scanning or compile-checking any Yu5h1Lib Unity project.
---

# Unity agent operations

This skill is the route to the tools agents use on Unity projects here. When a tool is added
(see [Tools](#tools)), it gets a row in that table in the same change. The work plan behind these
tools is [Agent 在 Unity 的工作效率](../../../Documentation/資料驅動的Agent翻譯器.md)
(Task ID `agent-data-translator`).

## Projects and editors

The agent tools hard-code no editor or project path. Each root comes from a command-line argument,
else from `Tools/agent/unity_paths.local.json`, one per machine and git-ignored:

| Local file key | Argument | Points to |
|---|---|---|
| `editorsRoot` | `--editors-root` | the folder holding one `<version>\Editor\Unity.exe` per installed editor (the install folder set in Unity Hub) |
| `projectsRoot` | `--projects-root` | the folder holding the Unity projects; `unity_compile.py` scans it for consumer projects |

`unity_batch.py` also takes `--editor <Unity.exe>` and `unity_compile.py` `--reference-project
<project>` for one run. A key may hold a list of folders. On a new machine, copy
`Tools/agent/unity_paths.example.json` to `unity_paths.local.json` beside it and fill in both roots.
When a setting is missing, or the project's version is not under the editors root, the tools stop
and name the setting, the version and the file to fill in. Environment variables are not read.
`python Tools/agent/unity_paths.py` prints the installed editors and every project with its version
and whether that editor is installed; use it instead of a list in this file.

Always take a project's editor from its `ProjectSettings/ProjectVersion.txt`, never from the `Unity`
environment variable. The oldest supported editor is BonghuoVR's, the newest is Yu5h1Lib Test's;
shared code must compile on both. Projects consume UnityExtension packages through `file:` paths in
`Packages/manifest.json`, so a package edit reaches every consuming project at its next import.

## One editor per project

Unity lets one editor process open a project at a time. A project is open when an editor holds
`<project>/Temp/UnityLockfile` (on Windows it opens the file without sharing, so any open or delete
fails with a sharing violation). The file alone proves nothing: Unity deletes `Temp` on a clean
exit but leaves the lockfile behind when batchmode exits on compile errors, and a lockfile nobody
holds is stale. The user usually keeps **Yu5h1Lib Test** open in the editor. Before batchmode, check
the lockfile; when an editor holds it, ask the user instead — never close or kill the user's editor. Use unityMCP for a project
that is open, batchmode for one that is not.

## Batchmode

Use the runner `Tools/agent/unity_batch.py` (see [Tools](#tools)): it picks the project's editor, refuses an
open project, deletes a stale lockfile, writes the log, enforces a timeout and summarises compile errors. The raw command it runs:

```text
"<editor>\Editor\Unity.exe" -batchmode -quit -projectPath "<project>" -logFile "<log>" [-executeMethod Namespace.Class.Method]
```

- Write logs and reports outside the repository, next to the project: the runner uses
  `<project's parent>\<project>-Build\logs\`.
- A run takes about 20 seconds with a warm Library and 1–2 minutes when it has to import
  (VCP 2026-10-22: 23 s). Run it once; do not loop.
- Success is exit code 0 plus no `error CS` in the log; the log ends with
  `Exiting batchmode successfully now!`. An `-executeMethod` method sets its own exit code with
  `EditorApplication.Exit`.
- **Tests**: pass `-runTests` after `--`, for example
  `python Tools/agent/unity_batch.py <project> -- -runTests -testPlatform EditMode -assemblyNames Yu5h1Lib.Common.Editor.Tests`.
  The runner sees `-runTests` and leaves out `-quit` (with it, Unity exits before any test runs and writes
  no results, exit 0); results go to `<project>-Build\logs\<stamp>-tests.xml` unless `-testResults` is given.
- Check `git status` of the project afterwards; a run may rewrite generated files, which belong
  to the project's owner, not to the agent.

## Editor scripts that change assets or scenes

Write them re-runnable, with a report-only pass first, following
`<projects root>\Virtual-Chat-Partner\Assets\Editor\CatSetup.cs`:

- `DryRun` lists every change it would make and writes nothing; `Apply` writes. Both are public
  static methods so batchmode can call them with `-executeMethod`.
- Applying twice changes nothing the second time.
- Each run writes a timestamped report to the project's `-Build` folder.

## unityMCP

- `refresh_unity` may refresh without compiling; use its force mode, then confirm with
  `read_console` before using new types.
- With several Unity instances connected, call `set_active_instance` first.
- Read editor state through resources (for example `mcpforunity://editor/state`) before acting.

## Compile checks on both editors

- **Core** (`Unity/Core`): `dotnet build Yu5h1Lib.Editor.csproj -c Release -f net48 -p:Unity=<BonghuoVR's editor\Unity.exe> -p:OutputPath=<Unity>\bin\Validation\Core6000_3\Release\`.
  `net48` keeps the post-build copy from overwriting `Packages/Core`; the normal build is
  `netstandard2.1` against the `Unity` variable (pass `-p:Unity=<newest editor\Unity.exe>` when the
  variable points to an editor that is not installed). Core changes need the user's
  authorization.
- **Why both editors**: Core once compiled on 6000.6 but broke on 6000.3 (`AssetCreationEndAction`
  missing; `FindObjectsByType` overloads differ). `#if` cannot help a DLL compiled once outside
  Unity.
- **Package code**: `python Tools/agent/unity_compile.py <X.asmdef>` compiles the asmdef's current sources
  without opening Unity, on the installed editors of the projects that use the assembly or its package
  (a version not installed is named in a note). It takes references and
  defines from a consumer project's generated `<Assembly>.csproj` on each editor (today BonghuoVR for 6000.3
  and Yu5h1Lib Test for 6000.6), so it matches Unity; without one it falls back to a generic set and
  says so in a note. A package no 6000.3 project installs (Addressables) has no csproj there: its Unity
  references (`Unity.Addressables`, `Unity.ResourceManager`) come from the packages that editor ships, compiled
  from source (see [Tools](#tools)). A consumer gets generated csproj files only after Unity has synced IDE
  projects there, and they age until the next sync; the tool warns when the one it uses no longer matches the
  asmdef. To regenerate a closed project's csproj files: `python Tools/agent/unity_batch.py <project> --method
  UnityEditor.SyncVS.SyncSolution` (BonghuoVR 2026-10-23: 58 s; the csproj files are gitignored there).

## Reading scene and asset data

Do not hand-parse scene, prefab or asset YAML. On 2026-10-22 a hand-written parse of VCP
ChatScene missed seven listeners and later counted neighbouring events, both silently; even the
corrected hand count double-counted the shared callbacks, which the inline SO export then exposed.
Start with the general object export for hierarchies, components and fields (what a prefab is
made of, what a field points at), the inline SO settings export for inline ScriptableObjects and
their events, and the UnityEvent report for wiring validity. The general export of a large scene is
big (BonghuoVR Main.unity, 2902 GameObjects: 25 MB), so query it with a script or `grep` rather
than reading it whole. When none covers the question, say so and propose extending one instead of
trusting an ad-hoc parse.

All three print the same paths: `Parent/Child (Component)`, with `#2`, `#3`… after a name that
repeats among siblings and after a component type that repeats on one GameObject. A `\`, `/` or `#`
inside a name is written `\\`, `\/` or `\#`, so `F10 TurnOn\/Off Simulator` is one object. Floating-point
values, vectors, quaternions and colours are written at full precision.

References (field values and Object-mode listener arguments) take one of these forms:

- `Parent/Child <GameObject>` or `Parent/Child (Component) <Type>`: an object in the same scene;
- `<asset path> <Type>`: a main asset;
- `<asset path> > Parent/Child (Component) <Type>`: a GameObject or component inside a prefab or model,
  by its path in that file;
- `<asset path> > <name> <Type>`: another sub-asset, with `#2`, `#3`… when sub-assets of that asset share
  its name and type name, numbered by local file id (Timeline tracks, markers, meshes of one model);
- `inline: <holder> > <field> <Type>`: an inline ScriptableObject, listed under `inlineObjects`;
- `transient: <path or name> <Type>`: an object only in memory that Unity does not save
  (`HideFlags.DontSaveInEditor` and not an asset, such as the mesh TextMeshPro generates); the saved file holds
  `null` there. Built-in resources (Cube mesh, LegacyRuntime font) carry that flag too but are assets;
- `null` when empty, `missing` when the stored object can no longer be loaded.

The general export leaves out GameObjects and components Unity does not save (TextMeshPro's generated
MeshFilter), and none of the outputs count them for `#n`.

Prefab instances and variants list every value as it is, and mark where it comes from: `added` on a
GameObject or component added in the instance or variant (an added nested prefab instance included) and on
everything under an added GameObject, `overrides` with the field paths that override the source (on a
GameObject: `m_Name`, `m_IsActive`, `m_TagString`, `m_Layer`; on a component also `m_Enabled` for `enabled`
and an event channel path, as in `events[].path`, when one of its listeners is overridden), and on an instance root
`removedComponents` and `removedGameObjects`, by their path in the source prefab.

## Tools

| Tool | Status | How to run |
|---|---|---|
| UnityEvent report (`Yu5h1Lib.EditorExtension.UnityEventReport.Run`, common Editor) | available | batchmode `-executeMethod Yu5h1Lib.EditorExtension.UnityEventReport.Run -ueScenes "Assets/A.unity;Assets/B.unity" -ueAssets "<paths>" -ueOut "<json>" [-ueBrokenOnly]`; exit code 1 means broken calls. In the editor: Tools/UnityEvent Viewer. Design: [UnityEvent監控](../../../Documentation/UnityEvent監控.md) |
| inline SO settings export (`Yu5h1Lib.EditorExtension.InlineObjectExport.Run`, common Editor) | available | `python Tools/agent/unity_batch.py <project> --method Yu5h1Lib.EditorExtension.InlineObjectExport.Run -- -ioScenes "Assets/A.unity;Assets/B.unity" -ioAssets "<paths>" -ioOut "<json>"`. Output: `totals` (listener count and dynamic count per event channel, split into `inline` objects and their `holders`, summed over every scene and asset of the run; for one scene's numbers export that scene alone), `holders` (each object holding inline SOs, with its own UnityEvents), `objects` (each inline SO: holder path, field path, type, name, every serialized field with its value, every UnityEvent channel with target, method, mode, argument, `callState` (`Off`, `EditorAndRuntime`, `RuntimeOnly`), status). References take the forms in [Reading scene and asset data](#reading-scene-and-asset-data), never fileID or GUID; no timestamp, so two runs diff cleanly |
| general object export (`Yu5h1Lib.EditorExtension.ObjectExport.Run`, common Editor) | available | `python Tools/agent/unity_batch.py <project> --method Yu5h1Lib.EditorExtension.ObjectExport.Run -- -oeScenes "Assets/A.unity;Assets/B.unity" -oeAssets "<prefabs, .asset files or folders>" -oeOut "<json>"`. Output: counts (`gameObjectCount`, `componentCount`, `missingScripts`, `missingReferences`, `brokenCalls`), `gameObjects` (depth-first in sibling order: `asset`, `path`, `active`, `tag`, `layer`, `prefab` = source prefab asset path on a prefab instance root or `missing`, `added`, `overrides`, `removedComponents`, `removedGameObjects`; `components` in GameObject order with `id`, `type`, `enabled`, `added`, `overrides`, `fields` and `events` written as in the inline SO export, Transform parent/children left out), `assets` (ScriptableObject assets with their fields and events), `inlineObjects` (as the inline SO export's `objects`). References and the prefab marks are read as [Reading scene and asset data](#reading-scene-and-asset-data) says; a missing-script component has type `(missing script)`. No fileID or GUID for references (a string field may still hold a GUID-shaped value of its own, such as a PlayableDirector exposed-reference key); no timestamp, so two runs diff cleanly. Design: [一般物件匯出](../../../Documentation/資料驅動的Agent翻譯器.md#一般物件匯出) |
| wiring check on player builds (`Yu5h1Lib.EditorExtension.WiringBuildCheck`, common Editor) | available, on by default | Runs by itself on every player build; off with Preferences > Yu5h1Lib Settings > CI/CD > Wiring report on build (EditorPrefs `Wiring_report_on_build`). Never fails the build. Logs `[WiringBuildCheck]` with connection counts and what changed since the previous build of the platform, and a warning listing each newly broken connection (`missing` reference, broken listener, missing script). Files in `<project>/Library/Yu5h1Lib/BuildWiring/<platform>/`: `wiring.txt` (one sorted line per connection of every scene in the build, starting with the scene path), `wiring.previous.txt`, `export.json` (ObjectExport of the scenes the latest build processed). Unity's incremental build skips unchanged scenes, so their lines are carried over from the previous build; lines of scenes left out of the build are dropped. Only build scenes are covered, not prefabs or assets loaded from code. Design: [建置時比對](../../../Documentation/資料驅動的Agent翻譯器.md#建置時比對) |
| GUID／asset index and reverse lookup (`Tools/agent/unity_guid.py`) | available | `python Tools/agent/unity_guid.py <project> find <guid>`, `guid <asset-path>` or `refs <guid-or-path>` (`--cache` adds Library/PackageCache, `--json` for JSON); a GUID given to `refs` must belong to an asset in the index (Library/PackageCache only with `--cache`), otherwise it is not found; exit 0 = found, 1 = not found, 2 = not a Unity project or bad arguments. Covers Assets, embedded and `file:` packages; reads only `.meta` guid lines and GUID strings |
| batchmode runner (`Tools/agent/unity_batch.py`) | available | `python Tools/agent/unity_batch.py <project> [--method Ns.Class.Method] [--timeout 600] [-- <Unity args>]`; exit 2 = refused (an editor holds the project's lockfile, the editor is missing, or the editor cannot be started on its own desktop), 124 = timed out; on Windows the editor and everything it starts run on a desktop of their own (`Tools/agent/desktop_process.py`, the one launcher for agent tools that start Unity or a player), so no window of theirs can take the keyboard, and they end when the runner times out, is interrupted or is killed; run Unity through this runner, not `Unity.exe` directly; a lockfile no editor holds is deleted with one `removed stale Temp/UnityLockfile` line and the run continues; otherwise Unity's exit code. With `-runTests` among the Unity args it omits `-quit`, writes `<stamp>-tests.xml` beside the log (unless `-testResults` is given), prints the totals and failed tests, and exits 0 = all passed, 1 = a test failed, 3 = Unity error (run error, compile errors, no result file, or no test ran — a wrong `-assemblyNames` or filter would otherwise look like a pass) |
| editor and project locations (`Tools/agent/unity_paths.py`) | available | `python Tools/agent/unity_paths.py [--editors-root DIR] [--projects-root DIR]` lists the installed editors and each project's version; `unity_batch.py` and `unity_compile.py` import it. Reads only the arguments, else `Tools/agent/unity_paths.local.json` (copy `unity_paths.example.json`); see [Projects and editors](#projects-and-editors) |
| Addressables content build (`Yu5h1Lib.EditorExtension.AddressablesContentBuild`, `com.yu5h1.addressables` Editor) | available | Closed project: `python Tools/agent/unity_batch.py <project> --method Yu5h1Lib.EditorExtension.AddressablesContentBuild.Run` (exit 0 built, 1 build error, 2 no Addressables settings). Open project over unityMCP: `execute_code` → `return Yu5h1Lib.EditorExtension.AddressablesContentBuild.Build();` (empty string = built). Call it instead of `AddressableAssetSettings.BuildPlayerContent`: it first marks Addressables' one-time 'Debug Build Layout' question as answered, a modal dialog that otherwise stops the editor and every unityMCP call until a person answers (Yu5h1LibTest 2026-10-23). Logs each bundle with its group |
| Addressables WebGL probe (`Tools/agent/unity_addressables_webgl.py`) | available | `python Tools/agent/unity_addressables_webgl.py "<projects root>\Yu5h1Lib Test"`; approved long build and temporary Player Settings changes required. Uses the existing remote test setup and AddressablesContentBuild; backs up/restores Player/User/Addressables settings. Isolated output and backup beside the project; starts no server. Browser procedure: [loader-handler, WebGL probe](../loader-handler.md#webgl-probe) |
| compile check without Unity (`Tools/agent/unity_compile.py`) | available | `python Tools/agent/unity_compile.py <X.asmdef> [--editors <v1>,<v2>] [--editors-root DIR] [--projects-root DIR] [--reference-project <project>] [--define S]`; exit 1 = an editor failed. Without `--editors` it checks the installed editors of the projects that use the asmdef (generated csproj) or its package (`Packages/manifest.json`), else every installed editor. A `WARNING: … looks stale` line means the consumer csproj it used lists other source files or project references than the asmdef has now (it names the counts and files and the project to regenerate in); the compile still runs on the current sources, but references and defines may be old. Referenced asmdefs are found under `UnityExtension/Packages` and `Unity/Core` and compiled first; a reference found in neither is looked up in the packages that editor ships, following the referencing package's `package.json` dependencies (`Data/Resources/PackageManager/BuiltInPackages/<name>`, else `…/Editor/<name>-<version>.tgz` extracted to the temp folder; the declared version when shipped, else the newest), compiled from source with the generic set and named in a note, their `precompiledReferences` (such as `nunit.framework.dll`) taken from the same packages; an asmdef that references a TestRunner assembly or `nunit.framework.dll` also gets the test framework, which Unity puts in every project without a package declaring it; one found nowhere stays a `not found` note |
| two-process LAN check of Combat-Aesthetics (`Combat-Aesthetics-Samples/Tools~/lan-probe/lan_probe.py`) | available | `python lan_probe.py build <player folder>`, then `run <out> --player <player folder> --plan falls --delay 70 --jitter 40 --loss 0.02`; plans, film strips and rejoin/kill checks in its [README](../../../../Combat-Aesthetics-Samples/Tools~/lan-probe/README.md). Release players only: a development player opens a debugging port on every address and Windows Firewall asks the user about each new path |

Tools under `Tools/agent/` are standard-library Python (decision `cli-tool-home`, 2026-10-22); run them
from the UnityExtension root. The official Unity CLI is not adopted here; see [unity-cli](../unity-cli/SKILL.md).
