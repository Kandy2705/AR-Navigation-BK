# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Unity 6000.3.11f1 AR campus-navigation app (Android, with an iOS runtime guard). The navigation core is **`Assets/ARNavB9V2`**: outdoor GPS guidance that hands over to MultiSet VPS visual localization inside buildings B9 and B10. The build starts with the app shell `Assets/Game/Bundles/Scenes/AppShell.unity`; the navigation scene `Assets/ARNavB9V2/Scenes/B9NavigationV2.unity` (second in the build) is loaded additively under the AR page. Untick AppShell in the build settings to run the navigation scene on its own.

The earlier hybrid indoor/outdoor system (`Assets/Code`, `Hybrid Navigation.unity`, the `HybridModeController` flow, many test scenes) was removed from this branch. It is preserved at the git tag `paper-b9-snapshot` (and branch `paper/merge-indoor-and-outdoor`) if anything has to be recovered.

## Build & Test Commands

Run from the repo root with the editor version in `ProjectSettings/ProjectVersion.txt`. On macOS the binary is `/Applications/Unity/Hub/Editor/6000.3.11f1/Unity.app/Contents/MacOS/Unity`. Close the Unity editor first: a project can only be open once.

```bash
# EditMode tests
Unity -batchmode -nographics -projectPath . -runTests -testPlatform EditMode -testResults Logs/editmode-results.xml -logFile -

# PlayMode tests
Unity -batchmode -nographics -projectPath . -runTests -testPlatform PlayMode -testResults Logs/playmode-results.xml -logFile -
```

`-nographics` has no GPU, so tests that create a `RenderTexture` fail there (`ApiTransportTests`). Run those from the Test Runner window.

Tests: `Assets/ARNavB9V2/Tests` (assembly `ARNav.B9V2.EditorTests`: adaptive policy, completion, foundation, handover geometry, outdoor) and `Assets/Tests/Editor/EditMode` (API transport, router, and one `UiCanvas*EditModeTests` class per phase, driven through `PageHarness`). Test method naming: `Method_WhenCondition_ExpectedResult`.

## Architecture

### Navigation core (`Assets/ARNavB9V2`)

Three assemblies, all referencing packages only (never project code): `ARNav.B9V2.Runtime`, `ARNav.B9V2.Editor`, `ARNav.B9V2.EditorTests`. Keep new navigation code inside them.

| Folder | Role |
|---|---|
| `Runtime/Reliability` | `B9ReliableNavigationController` owns the state machine GPS → transition PDR → MultiSet VPS. GPS is frozen at the outer handover volume and VPS takes over after a successful pose. `B9TransitionPdrTracker` is the short-range dead reckoning used between the two. `B9HandoverGateParameters` are the only values adapted at runtime. |
| `Runtime/Vps` | `B9VpsTransitionController` runs the automatic outdoor → B9 handover. The MultiSet SDK is accessed through reflection (internal API, no public interface); this is intentional, and `B9MultiSetSdk` holds those reads/writes. The scene's localizer is `MapLocalizationManager` (SDK 1.9.2, multi-frame query; the prefab file is named SingleFrameLocalizationManager but its component was swapped). Its response carries no confidence, so the 0.7 confidence floor (`sdkConfidenceThreshold`, read from `bestResult` / `_confidenceThreshold` on `SingleFrameLocalizationManager`) only applies if the scene switches back; each trial's `vps_query_config` event records which manager ran and whether the floor applied. `MapLocalizationManager` has a `hintPosition` field (format undocumented) and no hint radius. `B9MultisetLocalizationUx` shows the official localization loader. The SDK only signs in when `Resources/MultiSetConfig` exists, and a request without a token makes it call `SceneManager.LoadSceneAsync(0)`, which in the app reloads AppShell; so the scan keeps the localizer off until `PlayerPrefs["MultiSet.AccessToken"]` is set (asking `MultisetSdkManager` to sign in, failing after `signInTimeoutSeconds`). |
| `Runtime/Handover` | `B9HandoverVolume`, `B9PortalAnchor`, `B9BuildingTransitionGeometry`: measured doorway pairs between campus space and the MultiSet map. |
| `Runtime/Outdoor` | GPS pose, route (`B9OutdoorRouteController`, `B9RouteRibbonRenderer`), destination anchors, minimap, `B10EntranceGroup`. World X is East and Z is North. Each GPS fix is moved onto the nearest baked walkway within its own error (`MatchToWalkway`, 2-12 m) before `B9OutdoorPoseController` places the AR origin; on a device the route then starts under the AR camera (`RouteStartPosition`) and is refreshed as the camera moves (the editor keeps the GPS fix). A failed route calculation keeps the last drawn route and is retried every `routeRefreshSeconds`, never every frame. The compass is read on its own clock (`HeadingVersion`), never only with GPS fixes: turning the world toward a stale heading made the route turn with the phone. `B9CompassHeadingLock` aligns North in one step once the compass holds steady, then follows it gently (it starts turning above 6° and keeps turning until under 1°, 3 s time constant; it runs every frame because iOS repeats one compass value while the phone is still), and a lasting difference over 45° (AR tracking jumping after an interruption) is corrected at once; it starts over when the app resumes. A GPS fix moves the AR origin only when it disagrees with tracking by more than max(3 m, 60 % of its accuracy). The ribbon's ground follows the camera height minus the phone height with a 2.5 s time constant (jumps over 0.8 m are taken at once). |
| `Runtime/Indoor` | `B9IndoorPoseTracker` fuses AR visual-inertial motion with a step estimate and never moves the XR camera. Also route, minimap, step detector. |
| `Runtime/Adaptive` | On-device PPO policy ("HARMONY V6") that tunes the gate parameters once per second. Weights: `Resources/ARNavB9V2Policy/b9_handover_policy.json`. |
| `Runtime/Experiment` | Research logger, exporter and experiment profile for the paper (three-file CSV bundle). |
| `Runtime/Data`, `Data/Buildings` | ScriptableObject definitions: B9/B10 buildings, outdoor map calibration, destination catalog, indoor NavMesh data. |
| `Runtime/Scene` | Scene context components, `B9MapVisibility`, `B9IosRuntimeGuard`. |
| `Runtime/UI` | `B9NavigationHud`: the HUD logic (status texts, which buttons show, destination list, button commands) behind `IB9NavigationHudModel` / `B9NavigationHudState`. It draws nothing; the Canvas prefab `NavigationHudUI` (app side) renders it. The app has no UI Toolkit left at runtime (only the editor-side `PixelPerfectOverlay` uses it). |

MultiSet map data (`MAP_*`, `B10_MAP_*` prefabs) lives in `Assets/MultiSet/MapData`. `Assets/MultiSet/Resources` holds what the SDK loads by name (`MultiSetConfig` with the same credentials as the scene's `MultisetSdkManager`, `Shaders/RotateTexture`, the map-mesh materials); `B9MultiSetSignInTests` guards it. The builders under `Tools/AR Navigation V2/Maps` create and validate the B9/B10 map prefabs, so prefer re-running them over hand edits.

A duplicate AR Session breaks tracking; `Tools/Fix AR` removes the duplicate one in `OutdoorEnvironment`.

### App shell (`Assets/Game`)

The whole app shell is Unity Canvas (uGUI); the UI Toolkit shell (`Assets/UI`: UXML, USS, controllers) was removed. The UI font is Be Vietnam Pro (OFL, full Vietnamese; its TMP assets kept the GUIDs of the former Poppins ones, line height held at 150%). Layouts use the 375x812 Figma frame, which already keeps a 44-unit status bar and 34-unit home bar: `UiSafeArea` only adds the part of the safe area beyond those. One prefab per screen under `Assets/Game/Bundles/UI/<Name>UI/Prefabs`, shared prefabs (`AppCanvas`, `BottomNav`, `ConfirmSheet`, `BusyOverlay`, `StatusOverlay`, `PickerSheet`) and generated sprites in `Bundles/UI/Common`, scene `Bundles/Scenes/AppShell.unity`.

- `Scripts/Foundation/UI/NavigationManager.cs` is the router (global class): history stack, `Navigate`, `GoBack`, `NavigateFrom`, `ReturnTo`, `ResetTo`. `PageID.cs` lists the pages. `UiPage` is the base of every screen; `Common/` holds the shared widgets (namespace `Game.Foundation.UI`).
- `Scripts/Features/<Feature>`: `Auth` (login, forgot password, OTP, register), `Onboarding`, `Home` (`ArHudUI`, the overlay for the AR page), `Chat` (history, search, chat), `Settings` (settings, profile, change email/password, support, contact). The profile screen edits name, phone, gender and birthday through `PUT users/update-customer`, and the picture through `PUT users/avatar` (shrunk to 512 px JPEG; the backend returns a signed `avatarUrl`). Backend access is behind interfaces held in static holders (`AuthServices`, `ChatServices`, `AccountServices`) so tests swap them. `Scripts/Foundation/Net/ApiHelper.cs` and `Assets/RestClient` are the HTTP layer.
- AR page integration: `ArHudUI` (transparent overlay) and `NavigationHudUI` (prefab instance in the B9 scene, own canvas sorted 50 under AppCanvas 100, raised to 150 while its picker or research panel is open) talk through the static `ArNavigationBridge` (destination, clear route, HUD hidden while another page covers the camera). `ArNavigationSceneLoader` in AppShell loads the B9 scene the first time the AR page opens and turns the shell camera off. Not yet run on a device.

### Editor tooling

- `Tools/AR Navigation V2/*` builders create and update the B9 scene step by step (foundation, outdoor route, VPS handover, indoor navigation, MultiSet UX, reliability, maps). `Step 1`, `Step 2` and `Sync MapB9 + POIs From HybridGPSMap` read the removed reference scene `Assets/Scenes/HybridGPSMap.unity`, so they only run after restoring it from `paper-b9-snapshot`.
- `Tools/UI Canvas/*` (`Assets/Editor/UiCanvas`) generates the sprites, icons, fonts and every screen prefab and the AppShell scene; `Run Phase N Setup` runs a stage and renders previews to `Logs/UiPreview`. Do not re-run an earlier phase unless that screen has to change: a rebuild renumbers every fileID in its prefabs. `UiCanvasBatch.BuildAll` is the batch-mode entry (no previews: they need a GPU). `Run Navigation HUD Setup` (batch: `UiCanvasBatch.BuildNavigationHud`) builds `NavigationHudUI`, installs it in the B9 scene (`Install Navigation HUD In B9 Scene`) and rebuilds AppShell with its scene loader. Previews re-bake the dynamic font atlases: revert `Assets/Game/Bundles/Fonts/Game` afterwards unless glyphs were added on purpose.
- `Tools/Indoor/*` bakes the B9 NavMesh and fixes map mesh tags; `Tools/Fix AR/*` removes duplicate AR Sessions.
- `Assets/Editor/PixelPerfectOverlay.cs` overlays a design PNG on a uGUI Canvas in the Scene view (key `1`).

## Key External Packages

- `com.multiset.sdk`: MultiSet VPS visual localization.
- `com.unity.xr.arfoundation` / `com.unity.xr.arcore` 6.3.3: ARFoundation / ARCore.
- `com.unity.ai.navigation` 2.0.11: NavMesh runtime and baking.
- `com.unity.inputsystem` 1.19.0, `com.unity.render-pipelines.universal` 17.3.0 (URP), `com.unity.ugui` 2.0.0.
- `com.gamelovers.mcp-unity`: MCP bridge for editor integration.
- `com.yasirkula.nativegallery` 1.9.5 (MIT): photo library picker for the profile picture on iOS/Android, used behind the `NATIVE_GALLERY` define (`Tools/Build/Enable Native Gallery Define`); its iOS permission text is in `ProjectSettings/NativeGallery.json`. The editor picks a file instead.

## Coding Conventions

- C#, 4-space indentation, UTF-8.
- Types / methods / properties: `PascalCase`. Local variables / private fields: `camelCase`.
- One `MonoBehaviour` per file; filename must match class name.

## Commit Format

`<area>: <action>`, e.g. `b9-reliability: fix handover gate smoothing`, `ui-canvas: add login screen prefab`.

Keep commits atomic: code changes together with related scene/prefab/meta file updates. PRs require a summary, changed scenes/prefabs and test evidence (logs or screenshots). For UI changes include before/after screenshots.

## What Not To Edit

Do not commit or modify `Library/`, `Temp/`, or `Logs/`; they are generated by Unity and are gitignored. Always move assets together with their `.meta` file so GUID references survive.
