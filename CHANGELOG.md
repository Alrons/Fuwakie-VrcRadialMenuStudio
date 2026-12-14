# Changelog

All notable changes to **Fuwakie VRC Radial Menu Studio** are documented in this file.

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
