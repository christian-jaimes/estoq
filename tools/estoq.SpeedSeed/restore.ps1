# Restores the pre-seed backup taken before the speed check (newest pre-speed-* folder under %ProgramData%\estoq\Data).
$data = Join-Path $env:ProgramData 'estoq\Data'
$backup = Get-ChildItem $data -Directory -Filter 'pre-speed-*' | Sort-Object Name | Select-Object -Last 1
if (-not $backup) { throw 'No pre-speed-* backup found.' }
Get-Process estoq -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item "$data\estoq.db", "$data\estoq.db-wal", "$data\estoq.db-shm" -ErrorAction SilentlyContinue
Copy-Item "$($backup.FullName)\estoq.db" "$data\estoq.db"
Write-Host "Restored $($backup.Name)"
