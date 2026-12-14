# Contributing to Fuwakie VRC Radial Menu Studio

Thank you for helping improve **Fuwakie VRC Radial Menu Studio**!

## Guidelines

1. **Zero Hard Cross-Package Dependencies:**
   `VrcRadialMenuStudio` must compile completely standalone with only Unity + VRChat Avatars SDK3 installed. Any integration with external systems (`FuwakieLiltoon`, `FuwakiePoiyomi`, `Modular Avatar`, `VRCFury`, `Gesture Manager`) **must** use reflection or `SerializedObject` rather than direct `using` directives.
2. **Code Organization:**
   - Core serialized models & localization utilities go in `Editor/Core/`.
   - FX controller / AnimationClip / Menu / Manifest / MaterialSwap builders go in `Editor/Builder/`.
   - Dissolve bridge & Basic Lite shader preparation go in `Editor/Dissolve/`.
   - Gesture Manager / Play Mode integration goes in `Editor/Integrations/`.
   - IMGUI windows, wheel renderer, inspector panels, and popups go in `Editor/UI/`.
   - Runtime components belong strictly in `Runtime/` with no `UnityEditor` references.
3. **Localization:**
   All user-facing UI labels, tooltips, dialogs, and log messages should support `EN / RU / JP` via `RadialLoc.Pick(...)` / `L(...)`.
4. **Testing Before Opening a PR:**
   - Verify 0 compilation errors in both standalone mode (without full Fuwakie packages) and full mode.
   - Verify **VRChat SDK Control Panel Builder** reports zero missing parameter errors and avatars test cleanly in **Gesture Manager 3.9+**.

## Beta & Pull Request Workflow

- All new features and fixes are submitted through **Pull Requests** into `main` so changes can be reviewed before release.
- While the project is in **Beta**, upcoming test releases use SemVer prerelease tags (`vX.Y.Z-beta.N`, e.g., `v1.2.0-beta.1`), which GitHub Actions publishes automatically as GitHub **Pre-releases** and VPM beta updates.
