# Changelog

All notable changes to **Fuwakie VRC Radial Menu Studio** are documented in this file.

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
