# Fuwakie VRC Radial Menu Studio

Visual **VRChat Expressions Menu** editor & wardrobe/blendshape/material-variant studio for **Unity 2022.3 LTS**, with built-in **Basic Dissolve Lite** (compatible with both **lilToon** and **Poiyomi**), **Texture Quality Optimizer**, **Modular Avatar / VRCFury** interop, and **Gesture Manager** live testing.

[![Status: Beta](https://img.shields.io/badge/Status-Beta-orange.svg)](#status)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Unity 2022.3](https://img.shields.io/badge/Unity-2022.3%20LTS-black.svg)](https://unity.com/)
[![VRChat SDK3](https://img.shields.io/badge/VRChat-Avatars%20SDK3-1f8acd.svg)](https://creators.vrchat.com/)
[![Languages](https://img.shields.io/badge/UI-EN%20%7C%20RU%20%7C%20JP-brightgreen.svg)](#features)

<a id="status"></a>
> [!WARNING]
> **Public Beta:** `Fuwakie VRC Radial Menu Studio` is currently in active Beta. Please back up your avatar prefab / scene before testing. Future beta updates are published as SemVer `-beta.N` prereleases (enable **Show Prereleases** in ALCOM / VCC to receive beta builds), and bug reports are very welcome in [**GitHub Issues**](../../issues)!

> *Open-source core package (`VrcRadialMenuStudio`). Includes built-in **Basic Dissolve Lite** (free white-edge dissolve for up to 3 items or 1 Outfit folder per avatar) and full automatic integration if paid **Fuwakie lilToon** or **Fuwakie Poiyomi** extensions are present in the project.*

---

## Features

- **Interactive VRChat Radial Wheel & Tree View**
  - Visual 8-slice wheel editor, sub-menus, drag-and-drop object binding, custom icons, and multilingual UI (**English / Russian / Japanese**).
  - Accurate **VRChat Parameter Memory** counter (`256-bit` synced budget check).
  - Supports **Active at Spawn**, **Default (auto-restore when everything else is OFF)** with customizable **Default Ignore** rules, per-object **ON/OFF** states, **Hide While Active**, **Also Enable While Active**, and **Turn OFF Other Buttons**.
- **Material / Color Variants via Single Radial Dial**
  - Drop color prefabs or scene variants directly onto any item/outfit slot — only **1 base object** stays in the avatar hierarchy.
  - Combines item visibility (`0% = OFF / dissolved`) and all colorways (`1–100%` sectors) into one **8-bit Float Radial Puppet**.
  - Instant Scene View color preview + automatic **PhysBone Stretch** cyclic switching.
- **Built-in Basic Dissolve Lite (`lilToon` & `Poiyomi 8/9/10+`)**
  - Clean white-edge top-to-bottom dissolve for individual items, synchronized outfit folders (with seam offset), and modular BodyGuard handling (keeps base body meshes visible during 2s clothing dissolve transitions).
  - Zero cross-package compile dependencies — works standalone, and automatically upgrades to custom dissolve presets, gradients, particles, and full-avatar dissolve when [Fuwakie lilToon](https://alrons.booth.pm/items/9195927) or [Fuwakie Poiyomi](https://alrons.booth.pm/items/9358357) is installed.
- **Texture Quality Optimizer + Per-Object Exceptions**
  - Non-destructive resolution presets (`512`, `1024`, `2048`, `4096`) with **Crunch compression**, **Mip Streaming**, and **Kaiser** mipmap filtering.
  - Drag & Drop **Quality Exceptions** (e.g., keep face/hair at `2048` or `4096` without Crunch while compressing clothing/props).
- **BlendShape Studio**
  - Both **Button (ON/OFF, 1-bit)** and **Radial Dial (0–100%, 8-bit)** controls, **Capture from Scene**, shared-BlendShape conflict prevention, and live Scene View preview.
- **Gesture Manager Integration**
  - 1-click **Test (GM)** directly from the studio, auto-sync of isolated avatar Expression Parameters, and zero-conflict coexistence with existing VRChat SDK / Modular Avatar / VRCFury menus.

---

## Repository Layout

```text
Fuwakie-VrcRadialMenuStudio/
├── Packages/
│   └── com.alrons.fuwakie.radial-menu-studio/
│       ├── package.json
│       ├── Runtime/
│       │   ├── Fuwakie.VrcRadialMenuStudio.Runtime.asmdef
│       │   └── FuwakieRadialMenuHost.cs
│       └── Editor/
│           ├── Fuwakie.VrcRadialMenuStudio.Editor.asmdef
│           ├── Core/
│           │   └── RadialMenuModels.cs
│           ├── Builder/
│           │   ├── RadialMenuBuilder.cs
│           │   ├── RadialMenuBuilder.Fx.cs
│           │   ├── RadialMenuBuilder.MatSwap.cs
│           │   └── RadialMenuBuilder.Menu.cs
│           ├── Dissolve/
│           │   ├── RadialDissolveBridge.cs
│           │   └── RadialDissolveBridge.Build.cs
│           ├── Integrations/
│           │   └── RadialGestureManagerHost.cs
│           └── UI/
│               ├── RadialMenuStudioWindow.cs
│               ├── RadialMenuStudioWindow.Inspector.cs
│               ├── RadialMenuStudioWindow.MatSwap.cs
│               ├── RadialMenuStudioWindow.Popups.cs
│               └── RadialMenuStudioWindow.Wheel.cs
├── tools/
│   └── sync-from-unity.ps1
├── .github/
│   ├── ISSUE_TEMPLATE/
│   └── workflows/
│       └── release.yml
├── CHANGELOG.md
├── CONTRIBUTING.md
└── LICENSE
```

---

## Installation

### Option 1 (Recommended): VRChat Creator Companion (VCC) / ALCOM
1. Open **VCC** or **ALCOM** → **Settings** → **Packages** → **Add Repository**.
2. Paste this VPM repository URL:
   ```text
   https://raw.githubusercontent.com/Alrons/Fuwakie-VrcRadialMenuStudio/main/vpm/index.json
   ```
   *(Or click one-click link: [Add to VCC / ALCOM](vcc://vpm/addRepo?url=https%3A%2F%2Fraw.githubusercontent.com%2FAlrons%2FFuwakie-VrcRadialMenuStudio%2Fmain%2Fvpm%2Findex.json))*
3. Open your avatar project in VCC / ALCOM and install **Fuwakie VRC Radial Menu Studio** (future updates will appear automatically).

### Option 2: Unity Package Manager (UPM Git URL)
> **Note:** This URL is for Unity's built-in Package Manager only — do **not** paste `.git` URLs into VCC / ALCOM.
1. Open Unity (`Window -> Package Manager`).
2. Click `+ -> Add package from git URL...`.
3. Paste:
   ```text
   https://github.com/Alrons/Fuwakie-VrcRadialMenuStudio.git?path=/Packages/com.alrons.fuwakie.radial-menu-studio
   ```

### Option 3: Manual ZIP Release
1. Download the latest `.zip` from [**GitHub Releases**](../../releases).
2. Extract into your Unity project's `Packages/com.alrons.fuwakie.radial-menu-studio/` folder.

---

## Optional Full Dissolve Extensions (BOOTH)

If you want custom dissolve styles, multi-color edge gradients, particle effects, and full-avatar dissolve:
- **Fuwakie Poiyomi Dissolve:** https://alrons.booth.pm/items/9358357
- **Fuwakie lilToon Dissolve:** https://alrons.booth.pm/items/9195927

`VrcRadialMenuStudio` automatically detects either extension at runtime via reflection — no extra setup or recompilation fixes required.

---

## Русский / Краткое описание

> **Статус: Бета-версия.** Проект сейчас находится в активной открытой бете — перед тестами рекомендуется сделать резервную копию префаба или сцены аватара. Новые тестовые сборки выходят как prerelease-версии вида `-beta.N` (чтобы получать их в ALCOM / VCC, включите отображение prerelease-версий), а о любых багах можно сообщать в [**GitHub Issues**](../../issues).

**Fuwakie VRC Radial Menu Studio** — визуальный конструктор кругового меню VRChat для **Unity 2022.3 LTS**:
- Визуальное колесо 8 слотов и дерево меню, поддержка **RU / EN / JP**, точный подсчёт памяти VRChat (`256 бит`).
- Смена **вариантов материалов / расцветок** через один 8-битный кругляшок (`0% = ВЫКЛ`, `1–100%` — секторы расцветок), при этом в иерархии аватара остаётся только 1 базовый объект.
- Встроенное бесплатное растворение **Basic Dissolve Lite** для **lilToon** и **Poiyomi 8/9/10+** (до 3 отдельных вещей или 1 папки нарядов на аватаре) + автоматическая работа с полными версиями **Fuwakie** с [BOOTH](https://alrons.booth.pm/).
- **Оптимизатор качества текстур** (обратимое изменение `512 / 1024 / 2048 / 4096` + Crunch + Mip Streaming + Kaiser) с **индивидуальными исключениями** по объектам/материалам/текстурам.
- Умные правила **По умолчанию**, **Игнорировать для По умолчанию**, **Скрывать пока надето**, **Включать вместе с этим**, **Выключать при нажатии**, **BlendShapes** (кнопка или кругляшок) и **PhysBone-триггер**.
- Полная совместимость с **Modular Avatar**, **VRCFury** и моментальный запуск теста в **Gesture Manager**.

---

## Contributing & License

Pull requests, bug reports, and feature ideas are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md).
Licensed under the [MIT License](LICENSE).
