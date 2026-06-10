# compile_ivascale.ps1
# Compila GonsyIVAScalePatch.cs en GonsyIVAScale.dll
#
# USO: ejecuta desde PowerShell en la carpeta GonsyPatch/Cosas no usadas/
#   cd "...\GameData\GonsyPatch\Cosas no usadas"
#   .\compile_ivascale.ps1
#
# SALIDA: GameData/GonsyPatch/IVAPatch/Plugins/GonsyIVAScale.dll
# NO requiere referenciar FreeIva.dll (se usa reflexion en tiempo de ejecucion)

$ErrorActionPreference = "Stop"

$ScriptDir  = $PSScriptRoot
$GonsyPatch = (Get-Item $ScriptDir).Parent.FullName
$GameData   = (Get-Item $GonsyPatch).Parent.FullName
$KspRoot    = (Get-Item $GameData).Parent.FullName
$KspManaged = Join-Path $KspRoot "KSP_x64_Data\Managed"
$HarmonyDll = Join-Path $KspRoot "GameData\000_Harmony\0Harmony.dll"
$SourceFile = Join-Path $ScriptDir "GonsyIVAScalePatch.cs"
$PluginsDir = Join-Path $GonsyPatch "IVAPatch\Plugins"
$OutputDll  = Join-Path $PluginsDir "GonsyIVAScale.dll"

Write-Host "Rutas:"
Write-Host "  KSP root:    $KspRoot"
Write-Host "  KSP Managed: $KspManaged"
Write-Host "  Fuente:      $SourceFile"
Write-Host "  Salida DLL:  $OutputDll"
Write-Host ""

if (-not (Test-Path $SourceFile)) { Write-Error "Fuente no encontrado: $SourceFile"; exit 1 }
if (-not (Test-Path $KspManaged)) { Write-Error "KSP_x64_Data\Managed no encontrado"; exit 1 }
if (-not (Test-Path $HarmonyDll)) { Write-Error "0Harmony.dll no encontrado en: $HarmonyDll"; exit 1 }

if (-not (Test-Path $PluginsDir)) {
    New-Item -ItemType Directory -Path $PluginsDir | Out-Null
    Write-Host "Creada carpeta: $PluginsDir"
}

$cscCandidates = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$csc = $null
foreach ($path in $cscCandidates) { if (Test-Path $path) { $csc = $path; break } }
if (-not $csc) { Write-Error "csc.exe no encontrado. Instala .NET Framework 4.x Developer Pack."; exit 1 }
Write-Host "Compilador: $csc"

$refs = @(
    (Join-Path $KspManaged "Assembly-CSharp.dll"),
    (Join-Path $KspManaged "UnityEngine.dll"),
    (Join-Path $KspManaged "UnityEngine.CoreModule.dll"),
    (Join-Path $KspManaged "UnityEngine.UI.dll"),
    $HarmonyDll
)
foreach ($r in $refs) {
    if (-not (Test-Path $r)) { Write-Warning "Referencia no encontrada (puede ser OK): $r" }
}

$argList = @("/target:library", "/optimize+", "/out:$OutputDll") +
           ($refs | Where-Object { Test-Path $_ } | ForEach-Object { "/r:$_" }) +
           @($SourceFile)

Write-Host "`nCompilando..."
& $csc $argList

if ($LASTEXITCODE -ne 0) { Write-Error "Compilacion fallida con codigo $LASTEXITCODE"; exit 1 }

if (Test-Path $OutputDll) {
    $size = (Get-Item $OutputDll).Length
    Write-Host "`nOK: $OutputDll ($size bytes)"
    Write-Host "Reinicia KSP para cargar el plugin."
} else {
    Write-Error "La compilacion no genero el DLL esperado."
}
