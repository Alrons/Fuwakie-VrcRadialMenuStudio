# Changelog

All notable changes to **Fuwakie VRC Radial Menu Studio** are documented in this file.

## [1.2.16] - 2026-12-23
### Fixed
- **Preserved unsaved slots and open folder when toggling scene preview visibility:** Clicking `Hide` / `Preview` on clothing objects no longer triggers a full menu rebuild that jumped back to the root menu and cleared unsaved items. Background installer checks now also preserve unsaved edits and open empty/new folders.
- **Cleaned up orphaned radial dissolve VFX objects:** Deleting a folder or item now immediately removes its associated radial dissolve VFX objects, and each build (including empty-menu builds) automatically sweeps away any leftover orphaned radial VFX without touching standalone effects.
- **Controlled auxiliary outfit effects alongside visibility and dissolve transitions:** ParticleSystem (emission and renderer), Light, TrailRenderer, and LineRenderer components attached to managed outfits now cleanly turn off/on and sync with dissolve sweeps across Instant, Basic Lite, and Modular Avatar setups (without affecting Fuwakie VFX or originally disabled children).

### Changed
- **Hidden redundant per-object `ON / OFF` selector inside Outfit Folders:** Inside Outfit Folders (`Outfits` mode), outfits are always enabled when selected (and legacy `OFF` states are normalized to `ON`). The per-object `ON / OFF` selector remains available for regular toggles and clothing folders.

## [1.2.15] - 2026-12-23
### Fixed
- **Fixed dissolve cut-line bounds on outfits with non-unit transform scale:** Updated `BakeMesh(..., useScale: true)` world-space Y bounds calculation to use `localToWorldMatrix` (and ignore `NaN`/`Infinity` vertices), preventing outfits exported with `0.01` scale from inflating bounds by 100× and skipping the dissolve animation instantaneously.
- **Hardened asset folder creation in fresh projects:** Ensured existing on-disk folders are imported synchronously into Unity's AssetDatabase before calling `CreateFolder`, and registered the noise texture directory before writing assets, preventing duplicate numbered folders (`Name 1`, `Name 2`) and `Parent directory must exist` errors.

## [1.2.14] - 2026-12-22
### Fixed
- **Accurate standalone Fuwakie conflict detection:** Updated external effect detection to check all current Modular Avatar / VRCFury installer and VFX names strictly within the active avatar's folder (full-avatar dissolve is never flagged), preventing false negatives and cross-avatar matches.

### Added
- **In-menu standalone conflict banner with 1-click removal:** When a standalone Fuwakie lilToon/Poiyomi item or outfit effect overlaps with Radial Menu objects, the Studio now displays a warning banner with a button to remove the conflicting standalone effect cleanly (EN / RU / JP).
- **1-click recovery for hidden outfit child meshes:** Added a warning banner and restore button inside the slot editor whenever all expected-active child meshes inside a managed outfit prefab are left disabled in Hierarchy (without touching separately toggled child items or originally disabled prefab parts).

## [1.2.13] - 2026-12-17
### Changed
- **Unified full-version BOOTH store link:** Updated all upgrade links and documentation references to point to the combined Fuwakie (lilToon & Poiyomi) BOOTH listing (`https://alrons.booth.pm/items/9195927`).

## [1.2.12] - 2026-12-16
### Fixed
- **Menu scanner now detects VRCFury Toggle/Puppet/Modes features and nested Modular Avatar Menu Groups:** Expanded the root menu reader to recognize VRCFury `Toggle` (including radial sliders), `Puppet`, and `Modes` features as well as `ModularAvatarMenuGroup` and nested wrapper hierarchies under `ModularAvatarMenuInstaller`, ensuring all existing avatar controls appear accurately in the radial wheel.
- **BlendShape controls now take priority over external outfit/VRCFury FX layers:** Raised the Studio FX merge priority and added an avatar preprocess pass that reorders Studio BlendShape and override layers after third-party/VRCFury outfit layers (and before full-avatar dissolve layers) so configured BlendShape toggles and radial dials are no longer overwritten by other clothing layers.
- **BlendShape Dial Slider `At 0%` / `At 100%` sliders now mark unsaved changes and live-preview:** Editing min/max dial values now immediately updates the scene preview and flags the slot for saving.

### Changed
- **Default first-open UI language set to Japanese (`JP`):** On first launch (when no saved user preference exists yet), the Studio interface now defaults to Japanese while continuing to remember each user's chosen language (`EN / RU / JP`).

## [1.2.11] - 2026-12-16
### Fixed
- **Prevented dissolve transitions and VFX particles from firing on avatar equip in VRChat:** Added a `0.25s` silent spawn-settle state (`Init_Spawn`) to dissolve toggle, pooled outfit slot, and dissolve VFX Animator layers so VRChat ExpressionParameters (default, saved, and synced values) settle cleanly before routing directly into static `Init_ON`/`Init_OFF`/`Idle` states without triggering false dissolve-in/dissolve-out animations or mid-air particle slices on spawn.
- **Ensured dissolve VFX hierarchies are deactivated and stopped before VRChat build:** Added an avatar preprocess guard that disables and clears any dissolve VFX objects and particle emitters before avatar upload or Play Mode.

## [1.2.10] - 2026-12-16
### Fixed
- **Fixed shared BlendShapes being overwritten back to `0` on pooled/default outfits:** Moved the shared BlendShape baseline layer (`RadialSharedBS_Base`) strictly below all pooled, outfit-folder, and individual item layers, scanned all BlendShape owners uniformly (pools, items, outfit folders, toggle BlendShapes), and prevented inactive pool/outfit states from overwriting shared BlendShapes or leaking fallback BlendShapes when another sibling outfit is active.
- **Synchronized dissolve cut-line speed and start position across swapping outfits:** Computed unified world-Y bounds across connected components of mutually swapping outfits (combining pools, Float MaterialSwap outfits, individual toggles, and Outfit Folders) so outgoing and incoming dissolve lines start at the exact same height and travel at the exact same speed without opening a gap at the start or converging/overtaking near the end.
- **Enabled PhysBone pull triggers on pooled and outfit-folder items:** Added integer-parameter PhysBone pull trigger layer support so items grouped into dissolve pools or Outfit Folders properly respond to PhysBone stretch triggers.

### Improved
- **Exposed the Basic Dissolve Lite "Line Seam Offset" slider on individual items:** Made the cut-line seam offset slider (with a quick reset-to-default button) available on individual clothing/item slots as well as Outfit Folders, and persisted per-item seam offsets in the project manifest.

## [1.2.9] - 2026-12-16
### Fixed
- **Fixed VRChat upload dropping the merged FX controller:** Prevented build-time dissolve Material Swap hooks from replacing `baseAnimationLayers[FX]` with unpersisted in-memory `AnimatorController`, `AnimationClip`, and `Material` instances during VRChat builds (which caused Unity's prefab exporter to serialize FX as `null` in the uploaded `.vrca` even though Play Mode / Gesture Manager worked normally). When no clips require modification, no controller clone is created at all; when swap clips are modified on a real build, all controller, clip, and material assets are persisted cleanly and cleaned up on postprocess.
- **Fixed Expression Parameters `bitWidth` defaulting to `0` (2-bit quantization):** Parameter serialization and isolated Expression Parameters syncing now explicitly assign `bitWidth = 8` for `Float`/`Int` parameters and `bitWidth = 1` for `Bool` parameters, plus automatically sanitize existing zero-width entries on scene load and pre-upload build so smooth radial dials and multi-state integer pools retain full precision in live VRChat.

## [1.2.8] - 2026-12-16
### Fixed
- **Eliminated infinite dissolve loop & dual active buttons on `Default` fallback items:** Fixed one-way `Hide while active` from a standard toggle onto a `Default` fallback outfit so enabling the new outfit properly turns off the `Default` parameter (instead of keeping both buttons active), and added missing inactive-state guards on fallback `Init_ON -> Dissolve_OFF` transitions so a `Default` outfit can never loop `Init_ON <-> Dissolve_OFF <-> Init_OFF <-> Dissolve_ON` indefinitely.
- **Delayed `VRCPhysBone` activation until after dissolve finishes:** Incoming outfits now keep their `VRCPhysBone` components cleanly paused in rest pose during the dissolve-in animation and smoothly activate them right after the clothing finishes appearing (while outgoing outfits maintain natural physics until fade-out completes).

## [1.2.7] - 2026-12-16
### Fixed
- **Complete EN / RU / JP localization across dropdowns, popups, and detached windows:** Fixed the hardcoded Russian `[Вся папка: ...]` entry in the Hide-while-active folder picker so it properly displays in English (`[All in folder: ...]`), Russian (`[Вся папка: ...]`), and Japanese (`[フォルダ全体: ...]`), localized remaining untranslated labels (`(None)`, `Find`, `ON/OFF Clip`, BlendShape search popup hints, and Japanese delete confirmation), and synchronized live repaint + tab titles across Inspector, detached Studio, Menu Tree, and Slot Editor windows when switching `EN / RU / JP`.

## [1.2.6] - 2026-12-16
### Fixed
- **Eliminated NDMF Mip Streaming warning on `LiteDissolveNoise`:** Basic Dissolve Lite now generates its shared noise texture as a compressed `.png` with `Mip Streaming` enabled (and automatically enables `m_StreamingMipmaps` on any legacy `.asset` noise texture already referenced by existing materials).
- **Restored clean `GameObject.SetActive` toggling for outfits & PhysBone accessories:** Outfits with `ModularAvatarMergeArmature` / `VRCPhysBone` / empty FBX `Animator`s are now toggled via their root `GameObject` active checkbox (`m_IsActive`) instead of staying permanently active with individually disabled `SkinnedMeshRenderer`s — restoring convenient one-click Scene/Inspector previewing and pausing unworn outfit PhysBones in VRChat for better performance, while still preventing PhysBone gravity droop via automatic `Reset When Disabled` sanitization.

## [1.2.5] - 2026-12-16
### Fixed
- **Crash-safe atomic menu & FX controller builds:** Studio no longer clears `VRCExpressionsMenu` assets or deletes the existing `VrcRadialStudio_FX.controller` at the beginning of a build; instead, it builds into a temporary controller and commits menu/FX updates atomically only after all materials, clips, and layers succeed, preventing failed builds from wiping configured menus.
- **Automatic recovery of missing items from project manifest:** If a previously interrupted build left a Studio folder menu cleared in memory while the avatar's project manifest still contains the configured items, reopening or refreshing the menu now automatically restores those items (with all material variants, BlendShapes, and linking rules intact) so one click on **Save** rebuilds everything cleanly.

## [1.2.4] - 2026-12-16
### Fixed
- **Prevented `MissingReferenceException` on Material Variants after restarting Unity:** Material variant entries now persist strictly by asset GUID instead of writing session-ephemeral Unity `instanceID` references into project manifests, and runtime material lookups verify native object liveness/type before accessing shader properties.
- **No false "Save / Cancel" prompt when reopening already-built avatars:** Opening an existing avatar after a package update no longer marks already-saved slots as unsaved; instead, outdated PhysBone/Animator setups are migrated cleanly only when launching a Gesture Manager test (`▶ Test (GM)`) on an affected avatar.

## [1.2.3] - 2026-12-16
### Fixed
- **Clean rest-pose restoration for PhysBone accessories (`Reset When Disabled` & `Animator` culling):** Automatically enables `resetWhenDisabled` on managed non-posing `VRCPhysBone` components and sets child accessory `Animator` components to `AlwaysAnimate` during build, preventing gravity-compounded droop in Unity Editor / Gesture Manager when accessories are toggled or re-enabled.
- **Zero Edit-Mode `GameObject.SetActive(false)` on physics/MA accessories:** Spawn-state application and Scene Preview buttons now keep PhysBone / Modular Avatar / Animator accessory roots active and toggle only their visual `Renderer.enabled` state, while dissolve clip builders reliably write `m_Enabled` curves even when renderers start disabled in Edit Mode.
- **Automatic rebuild prompt after package updates:** Added a builder revision check to project manifests so updating the package via VCC / ALCOM automatically flags outdated saved slots for rebuild, ensuring testers never silently preview stale clips from an older release.

## [1.2.2] - 2026-12-16
### Fixed
- **Preserved PhysBone / Animator / Modular Avatar physics on toggle:** Accessories containing `VRCPhysBone`, `DynamicBone`, embedded `Animator`, `ModularAvatarBoneProxy` / `MergeArmature`, or nested armatures are now toggled via `Renderer.m_Enabled` instead of cycling `GameObject.m_IsActive` (`0 <-> 1`), preventing PhysBone re-initialization and compounded gravity droop after toggling items off and back on.
- **Smooth `lilToon Fur` dissolve and PhysBone gravity bounds:** Added reliable `AssetDatabase` lookup fallbacks for custom `lilToon Fur` dissolve shaders (preventing fur sub-meshes from snapping off halfway) and accounted for hanging PhysBone gravity drop when computing vertical dissolve bounds so hanging accessories dissolve smoothly to the very end.
- **Meshless renderer guard in static dissolve states:** Empty placeholder renderers without an assigned mesh are now skipped consistently in static dissolve state clips as well.

## [1.2.1] - 2026-12-16
### Fixed
- **Save / Build crash (`MissingComponentException: There is no 'MeshFilter'`) on meshless renderers:** Fixed unsafe null-conditional `GetComponent<MeshFilter>()?.sharedMesh` checks during dissolve bounds computation that caused `Save` / `Build` to abort whenever a target object contained an empty `SkinnedMeshRenderer` (with no assigned mesh), a `MeshRenderer` without a `MeshFilter`, or non-mesh renderers such as `ParticleSystemRenderer`.
- **Safe empty-renderer & destroyed-reference guards:** Meshless placeholder renderers are now skipped cleanly during dissolve clip generation, and remaining null-conditional checks on Unity objects in Material Variants and Inspector lookups now use explicit Unity null checks.

## [1.2.0] - 2026-12-15
### Added
- **External BlendShape system detection (`ModularAvatarShapeChanger`, Avatar Optimizer `RemoveMeshByBlendShape`, and outfit-scoped `ModularAvatarMergeAnimator` FX clips):**
  - Outfit BlendShapes driven non-destructively (where live body weights read `0` in Edit Mode) are now automatically detected and listed inside the slot's **BlendShapes** inspector card with one-click individual (`+`) or batch (`Import All`) import.
  - Upgraded **Capture from Scene** and searchable BlendShape pickers to include and tag externally driven shapes (`[MA Delete]`, `[MA Shape]`, `[AAO]`, `[Outfit FX]`) alongside live Scene weights.
- Marked package & repository explicitly as **Public Beta** in `README.md`, `package.json`, and `CONTRIBUTING.md`.
- Configured GitHub Actions release pipeline to automatically publish SemVer prerelease tags (e.g., `v*-beta.N`) as GitHub **Pre-releases** alongside `vpm/index.json` updates, with a Pull Request workflow targeting `main`.

### Fixed
- **Basic Dissolve Lite for complex lilToon outfits (`Fur`, `Lite`, `Refraction/Gem`, `IDMask`):**
  - Stock `lilToonFur` slots (without full Fuwakie FurDissolve) now preserve their fluffy fur shader and vanish cleanly at their vertical bounds instead of losing fur or getting stuck visible.
  - `lilToonLite` materials automatically upgrade to full dissolve-capable lilToon Cutout/Transparent variants, while `Refraction` / `Gem` materials stay intact at rest and use cutout dissolve twins even inside single-dial Color Variant slots.
  - Clears lingering `_IDMaskControlsDissolve` / `_DissolveMask` overrides and guarantees a valid noise texture so no mesh sub-parts stay stuck mid-dissolve.
- **Modular Avatar `MergeArmature` / `BoneProxy` reparented accessories:** Toggling or dissolving an outfit prefab now also animates child accessories reparented onto avatar bones (`ModularAvatarBoneProxy` and renderer-bearing nodes inside `ModularAvatarMergeArmature`) so attached props never remain floating behind.
- **Modular Avatar FX priority refined (`layerPriority = 1`):** Overrides default-priority (`0`) avatar and outfit toggles while leaving higher-priority FX overlays (such as custom AFK / locomotion addons) unobstructed.

## [1.1.2] - 2026-12-14
### Fixed
- **Deleted folders/items showing up on first Play Mode entry:** Deleting any built slot or sub-menu folder now immediately prunes stale `VRCExpressionsMenu` controls, deletes orphaned `Menus/Menu_*.asset` files, updates avatar parameters, and flushes saved assets cleanly before Play Mode / Gesture Manager starts (instead of running mid-transition), eliminating ghost items that previously vanished only after re-entering Play Mode.
- **Basic Dissolve Lite timing on small accessories:** Fixed `SkinnedMeshRenderer.BakeMesh(..., true)` double-scaling in world bounds calculation, replaced oversized fixed vertical padding with height-proportional padding, and properly scaled lilToon/Poiyomi edge width, noise strength, and seam offset to small accessory bounds so small items dissolve evenly from 0% to 100% without late starts or early cutoffs.
- **Per-object `OFF` states & FX priority:** Studio's Modular Avatar FX installer now merges with elevated `layerPriority = 50` (overriding default-priority avatar toggles cleanly), supports per-object `OFF` states in Outfits folders and existing VRChat controls, uses unique parameter-based clip names to prevent filename collisions, warns immediately if a non-hierarchy Prefab asset is dropped into Target Objects, and falls back directly to an isolated `VRCAvatarDescriptor` FX controller if neither Modular Avatar nor VRCFury is present.

## [1.1.1] - 2026-12-14
### Added
- **Official VPM Repository (`vpm/index.json`) for VRChat Creator Companion (VCC) & ALCOM:** Testers and users can now add the repository directly in VCC / ALCOM and receive automatic updates.
- Automated `vpm/index.json` publishing in GitHub Actions release workflow with SHA-256 verification.

### Fixed
- Made `Modular Avatar` optional in `vpmDependencies` (only `com.vrchat.avatars >= 3.5.0` is strictly required) so VCC / ALCOM installs cleanly even without extra third-party repositories added.

## [1.1.0] - 2026-12-14
### Added
- **Split Save / Cancel wheel center:** When unsaved edits exist, the center button splits horizontally into **Save (top 75%)** and **Cancel (bottom 25%)**, allowing instant rollback of accidental changes without rebuilding.
- **Per-slot Texture Quality & Exceptions:** Each item/outfit slot now remembers its own resolution (`512 / 1024 / 2048 / 4096`), `Crunch` toggle, and **Slot Quality Exceptions** list (with automatic detection of current texture settings and migration of legacy avatar-wide exceptions).
- **Batched Apply for Quality Exceptions:** Changing exception resolutions or toggling Crunch/Sharp no longer triggers immediate Unity reimports on every click; changes apply in one batch via the highlighted **Apply \*** button, while **Apply to Whole Avatar** continues to respect exceptions from all slots.

### Fixed
- **4K Texture Restoration:** Updating texture quality now reliably updates `Default` and `Standalone` platform importer overrides, resolves material variant GUIDs, and refreshes the Scene View so raising textures back to `4096` visually applies immediately.
- **Wheel Center Reset on Cancel:** Discarding unsaved changes now cleanly resets unsaved flags across the entire menu tree so the Save/Cancel center immediately returns to the normal folder state.

## [1.0.0] - 2026-12-14
### Added
- Initial public open-source release packaged cleanly as a UPM/VPM-compatible Unity module (`com.alrons.fuwakie.radial-menu-studio`).
- Interactive VRChat Radial Wheel editor with Tree View and multilingual UI (`EN / RU / JP`).
- Single-dial Material/Color Variant swapping (`0% = OFF`, `1-100% = Color Sectors`), Scene View preview, and cyclic PhysBone pull trigger.
- Built-in **Basic Dissolve Lite** supporting both `lilToon` and `Poiyomi 8/9/10+`, plus automatic reflection bridge to full `FuwakieLiltoon` / `FuwakiePoiyomi`.
- Wardrobe rules: **Active at Spawn**, **Default fallback** with **Default Ignore**, **Hide While Active**, **Also Enable While Active**, **Turn OFF Other Buttons**, and **Per-Object ON/OFF states**.
- Non-destructive **Texture Quality Optimizer** (`512/1024/2048/4096`, Crunch, Mip Streaming, Kaiser) with persistent **Per-Object/Material/Texture Quality Exceptions**.
- Modular Avatar `ObjectToggle` -> BodyGuard transfer (keeps base body meshes visible throughout dissolve transitions), plus orphan material & shared noise/clip deduplication.
- Non-UTF/CJK/Cyrillic parameter collision protection, Gesture Manager quick test, and full multi-system menu scanning (`VRChat` + `Modular Avatar` + `VRCFury`).
