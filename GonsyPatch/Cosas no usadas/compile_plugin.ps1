# compile_plugin.ps1
# Compila GonsyBandPower.cs en GonsyBandPower.dll usando el compilador C# de .NET Framework.
#
# USO: ejecuta este script desde PowerShell estando en la carpeta GonsyPatch/Cosas no usadas/
#   cd "...\GameData\GonsyPatch\Cosas no usadas"
#   .\compile_plugin.ps1
#
# SALIDA: GameData/GonsyPatch/RealantennasPatch/Plugins/GonsyBandPower.dll
# REQUIERE: .NET Framework 4.x (csc.exe) — normalmente instalado con Windows / Visual Studio

$ErrorActionPreference = "Stop"

# --- Rutas ---
# Este script está en GonsyPatch\Cosas no usadas\
# Subir 3 niveles: Cosas no usadas → GonsyPatch → GameData → KSP root
$ScriptDir    = $PSScriptRoot
$GonsyPatch   = (Get-Item $ScriptDir).Parent.FullName
$GameData     = (Get-Item $GonsyPatch).Parent.FullName
$KspRoot      = (Get-Item $GameData).Parent.FullName
$KspManaged   = Join-Path $KspRoot "KSP_x64_Data\Managed"
$HarmonyDll   = Join-Path $KspRoot "GameData\000_Harmony\0Harmony.dll"
$SourceFile   = Join-Path $ScriptDir "GonsyBandPower.cs"
$PluginsDir   = Join-Path $GonsyPatch "RealantennasPatch\Plugins"
$OutputDll    = Join-Path $PluginsDir "GonsyBandPower.dll"

Write-Host "Rutas:"
Write-Host "  KSP root:    $KspRoot"
Write-Host "  KSP Managed: $KspManaged"
Write-Host "  Fuente:      $SourceFile"
Write-Host "  Salida DLL:  $OutputDll"
Write-Host ""

# --- Verificaciones previas ---
if (-not (Test-Path $SourceFile)) {
    Write-Error "No se encontró el fuente: $SourceFile"
    exit 1
}
if (-not (Test-Path $KspManaged)) {
    Write-Error "No se encontró KSP_x64_Data\Managed en: $KspManaged"
    exit 1
}
if (-not (Test-Path $HarmonyDll)) {
    Write-Error "No se encontró 0Harmony.dll en: $HarmonyDll"
    exit 1
}

# --- Crear carpeta Plugins si no existe ---
if (-not (Test-Path $PluginsDir)) {
    New-Item -ItemType Directory -Path $PluginsDir | Out-Null
    Write-Host "Creada carpeta: $PluginsDir"
}

# --- Localizar csc.exe ---
$cscCandidates = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$csc = $null
foreach ($path in $cscCandidates) {
    if (Test-Path $path) { $csc = $path; break }
}
if (-not $csc) {
    Write-Error @"
No se encontró csc.exe (compilador C# de .NET Framework 4.x).
Opciones para instalarlo:
  1. Instala Visual Studio Community (gratuito) con el workload ".NET desktop development"
  2. Instala el .NET Framework 4.7.2 Developer Pack
"@
    exit 1
}
Write-Host "Compilador: $csc"

# --- Referencias ---
$refs = @(
    (Join-Path $KspManaged "Assembly-CSharp.dll"),
    (Join-Path $KspManaged "UnityEngine.dll"),
    (Join-Path $KspManaged "UnityEngine.CoreModule.dll"),
    $HarmonyDll
)
foreach ($r in $refs) {
    if (-not (Test-Path $r)) {
        Write-Warning "Referencia no encontrada (puede ser OK): $r"
    }
}

# --- Compilar (array de argumentos para evitar que PowerShell interprete / como división) ---
$argList = @("/target:library", "/optimize+", "/out:$OutputDll") +
           ($refs | Where-Object { Test-Path $_ } | ForEach-Object { "/r:$_" }) +
           @($SourceFile)

Write-Host "`nCompilando..."
& $csc $argList

if ($LASTEXITCODE -ne 0) {
    Write-Error "La compilación falló con código $LASTEXITCODE."
    exit 1
}

if (Test-Path $OutputDll) {
    $size = (Get-Item $OutputDll).Length
    Write-Host "`nOK: $OutputDll ($size bytes)"
    Write-Host "El juego cargará el plugin automáticamente en el próximo arranque."
} else {
    Write-Error "La compilación no generó el DLL esperado."
}
