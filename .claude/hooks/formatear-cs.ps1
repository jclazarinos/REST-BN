# Hook PostToolUse (Edit|Write): formatea el archivo .cs que Claude acaba de editar.
# Recibe por stdin el JSON del hook: { "tool_input": { "file_path": "..." }, ... }
# Usa `dotnet format whitespace --folder` (no compila la solución → rápido, ~1-2 s).
# Respeta las reglas de .editorconfig.

$ErrorActionPreference = 'Stop'

$payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
$archivo = $payload.tool_input.file_path
if (-not $archivo) { $archivo = $payload.tool_response.filePath }

if (-not $archivo -or $archivo -notmatch '\.cs$' -or -not (Test-Path $archivo)) { exit 0 }

$raiz = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { (Resolve-Path "$PSScriptRoot/../..").Path }
$relativo = [System.IO.Path]::GetRelativePath($raiz, (Resolve-Path $archivo).Path)

Push-Location $raiz
try {
    dotnet format whitespace --folder --include $relativo --verbosity quiet
}
finally {
    Pop-Location
}
exit 0
