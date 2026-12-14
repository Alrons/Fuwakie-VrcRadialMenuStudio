param(
    [string]$UnityProjectRoot = "B:\Avatars\(Fuwakei) - Poiyomi Edition testing on many avatars"
)

$ErrorActionPreference = "Stop"
$srcBase = Join-Path $UnityProjectRoot "Assets\Fuwakie\VrcRadialMenuStudio"
$pkgRoot = Join-Path (Split-Path -Parent $PSScriptRoot) "Packages\com.alrons.fuwakie.radial-menu-studio"

$fileMap = @{
    "Runtime\fuwakieradialmenuhost.cs"                    = "Runtime\FuwakieRadialMenuHost.cs"
    "Editor\vrcradialmenumodels.cs"                       = "Editor\Core\RadialMenuModels.cs"
    "Editor\vrcradialmenubuilder.cs"                      = "Editor\Builder\RadialMenuBuilder.cs"
    "Editor\vrcradialmenubuilder.fx.cs"                   = "Editor\Builder\RadialMenuBuilder.Fx.cs"
    "Editor\vrcradialmenubuilder.matswap.cs"              = "Editor\Builder\RadialMenuBuilder.MatSwap.cs"
    "Editor\vrcradialmenubuilder.menu.cs"                 = "Editor\Builder\RadialMenuBuilder.Menu.cs"
    "Editor\vrcradialdissolvebridge.cs"                   = "Editor\Dissolve\RadialDissolveBridge.cs"
    "Editor\vrcradialdissolvebridge.build.cs"             = "Editor\Dissolve\RadialDissolveBridge.Build.cs"
    "Editor\vrcradialgesturemanagerhost.cs"               = "Editor\Integrations\RadialGestureManagerHost.cs"
    "Editor\vrcradialmenustudiowindow.cs"                 = "Editor\UI\RadialMenuStudioWindow.cs"
    "Editor\vrcradialmenustudiowindow.inspector.cs"       = "Editor\UI\RadialMenuStudioWindow.Inspector.cs"
    "Editor\vrcradialmenustudiowindow.matswap.cs"         = "Editor\UI\RadialMenuStudioWindow.MatSwap.cs"
    "Editor\vrcradialmenustudiowindow.popups.cs"          = "Editor\UI\RadialMenuStudioWindow.Popups.cs"
    "Editor\vrcradialmenustudiowindow.wheel.cs"           = "Editor\UI\RadialMenuStudioWindow.Wheel.cs"
}

foreach ($entry in $fileMap.GetEnumerator()) {
    $src = Join-Path $srcBase $entry.Key
    $dst = Join-Path $pkgRoot $entry.Value
    $dstDir = Split-Path -Parent $dst
    if (!(Test-Path $dstDir)) {
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    }
    Copy-Item -LiteralPath $src -Destination $dst -Force
    Write-Host "Synced $($entry.Value)"
}
