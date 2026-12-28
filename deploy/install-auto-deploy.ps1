# Cài CD tự kéo bản mới (pull-based) cho HR Portal trên MÁY CHỦ (Windows + Docker Desktop + Git for Windows).
# Chỉ chạy một lần trên máy chủ; các thành viên khác KHÔNG cần chạy, họ chỉ cần push/merge vào main.
#
#   powershell -ExecutionPolicy Bypass -File deploy\install-auto-deploy.ps1 [-EnvSource D:\Projects\HR\.env]
#
# Tạo:  %USERPROFILE%\hr-cd\
#         app\             bản clone riêng của repo (không đụng thư mục làm việc của bạn)
#         .env             bản sao .env của máy chủ (mật khẩu DB, JWT, SMTP...) - không nằm trong git
#         auto-deploy.sh   script triển khai (bản sao từ deploy\auto-deploy.sh)
#         state\ logs\ backups\
#       Task Scheduler "HR Portal Auto Deploy": khi đăng nhập Windows + lặp lại mỗi 5 phút.
param(
    [string]$EnvSource = (Join-Path (Split-Path $PSScriptRoot -Parent) '.env'),
    [string]$RepoUrl = 'https://github.com/baong-hub/hr-project.git',
    [int]$IntervalMinutes = 5
)
$ErrorActionPreference = 'Stop'

$Root = Join-Path $env:USERPROFILE 'hr-cd'
$App = Join-Path $Root 'app'
$Bash = 'C:\Program Files\Git\bin\bash.exe'
$TaskName = 'HR Portal Auto Deploy'

if (-not (Test-Path $Bash)) { throw "Không thấy Git Bash tại $Bash" }
if (-not (Test-Path $EnvSource)) { throw "Không thấy file .env của máy chủ: $EnvSource" }

foreach ($d in @($Root, (Join-Path $Root 'state'), (Join-Path $Root 'logs'), (Join-Path $Root 'backups'))) {
    New-Item -ItemType Directory -Force $d | Out-Null
}

if (-not (Test-Path (Join-Path $App '.git'))) {
    Write-Host "Clone $RepoUrl -> $App"
    git -c core.autocrlf=false clone --quiet $RepoUrl $App
    if ($LASTEXITCODE -ne 0) { throw 'git clone thất bại' }
}

$EnvTarget = Join-Path $Root '.env'
if (Test-Path $EnvTarget) {
    Write-Host "Giữ nguyên $EnvTarget (đã có). Muốn cập nhật thì chép đè bằng tay."
} else {
    Copy-Item $EnvSource $EnvTarget
    Write-Host "Đã chép .env -> $EnvTarget"
}

# Chép script với xuống dòng LF (bash không chạy được CRLF).
$src = Join-Path $PSScriptRoot 'auto-deploy.sh'
$text = [IO.File]::ReadAllText($src) -replace "`r`n", "`n"
[IO.File]::WriteAllText((Join-Path $Root 'auto-deploy.sh'), $text, (New-Object Text.UTF8Encoding($false)))

$script = (Join-Path $Root 'auto-deploy.sh') -replace '\\', '/'
$action = New-ScheduledTaskAction -Execute 'C:\Windows\System32\conhost.exe' `
    -Argument "--headless `"$Bash`" `"$script`"" -WorkingDirectory $Root
$repeat = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) `
    -RepetitionInterval (New-TimeSpan -Minutes $IntervalMinutes)
$logon = New-ScheduledTaskTrigger -AtLogOn -User "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 1) `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger @($repeat, $logon) -Principal $principal `
    -Settings $settings -Description 'HR Portal: kéo bản đã qua CI/CD trên main từ GHCR và triển khai lên link public' -Force | Out-Null

Write-Host "Đã đăng ký task '$TaskName' (mỗi $IntervalMinutes phút + khi đăng nhập)."
Write-Host "Nhật ký: $Root\logs\auto-deploy.log   Trạng thái: $Root\state\last-check"
