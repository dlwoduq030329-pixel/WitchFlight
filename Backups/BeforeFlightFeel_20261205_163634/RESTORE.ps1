# 비행 손맛(카메라 지연/사선/롤 강화, 기수 선회, 조향 가속) 작업 이전 상태로 되돌립니다.
# 실행: 프로젝트 루트에서
#   powershell -ExecutionPolicy Bypass -File Backups/BeforeFlightFeel_20261205_163634/RESTORE.ps1
$ErrorActionPreference = 'Stop'
$backup = $PSScriptRoot
$root = Resolve-Path (Join-Path $backup '..\..')

Copy-Item (Join-Path $backup 'CameraFollow.cs') (Join-Path $root 'Assets\Script\Camera\CameraFollow.cs') -Force
Copy-Item (Join-Path $backup 'FlightVisualBob.cs') (Join-Path $root 'Assets\Script\FlightVisualBob.cs') -Force
Copy-Item (Join-Path $backup 'EquipmentStatTable.asset') (Join-Path $root 'Assets\Resources\EquipmentStatTable.asset') -Force

# 이번 작업에서 새로 만든 파일 제거
foreach ($rel in @('Assets\Script\Camera\CameraFollow.TurnFeel.cs', 'Assets\Script\Camera\CameraFollow.TurnFeel.cs.meta')) {
    $path = Join-Path $root $rel
    if (Test-Path $path) { Remove-Item $path -Force }
}
Write-Host 'Restored flight feel files to the 2026-12-05 16:36 backup.'
