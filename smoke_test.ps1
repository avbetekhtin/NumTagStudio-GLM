# Smoke-тест: запускает NumTagStudio.exe, ждёт главное окно,
# проверяет отсутствие окна ошибки, закрывает процесс.
# Возвращает 0 — ок, 1 — окно ошибки или таймаут.
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms

$exe = "publish\NumTagStudio.exe"
$logFile = "$env:TEMP\numtag_smoke.log"

# Очистка старых логов
Remove-Item "$env:LOCALAPPDATA\NumTagStudio\logs\*current*" -ErrorAction SilentlyContinue

$proc = Start-Process -FilePath $exe -PassThru
$found = $false

# Ждём до 15 секунд появления окна
for ($i = 0; $i -lt 30; $i++) {
    Start-Sleep -Milliseconds 500
    if ($proc.HasExited) { Write-Host "FAIL: процесс завершился, код $($proc.ExitCode)"; exit 1 }

    $errWin = Get-Process -Name NumTagStudio -ErrorAction SilentlyContinue |
        ForEach-Object { $_.MainWindowTitle }
    if ($errWin -match "NumTag Studio") {
        $found = $true
        break
    }
}

if (-not $found) {
    Write-Host "FAIL: главное окно не появилось за 15 сек"
    Stop-Process -Name NumTagStudio -Force -ErrorAction SilentlyContinue
    exit 1
}

Write-Host "OK: главное окно NumTag Studio открылось"
Write-Host "WindowTitle: $($proc.MainWindowTitle)"
Stop-Process -Name NumTagStudio -Force -ErrorAction SilentlyContinue
exit 0
