$exePath = Join-Path $PSScriptRoot 'src\LanClipboard\bin\Release\net8.0-windows\LanClipboard.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "找不到已编译程序：$exePath"
}

Start-Process -FilePath $exePath -WorkingDirectory (Split-Path $exePath) `
    -ArgumentList @('--profile', 'A', '--port', '45832') -WindowStyle Hidden
Start-Process -FilePath $exePath -WorkingDirectory (Split-Path $exePath) `
    -ArgumentList @('--profile', 'B', '--port', '45833') -WindowStyle Hidden

Write-Host '已启动模拟实例 A（45832）和 B（45833）。请在系统托盘中操作。'
