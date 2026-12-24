<#
.SYNOPSIS
    Installs ADA and works through setup the way a person would, then uses it.

.DESCRIPTION
    For a throwaway Windows PC, such as GitHub's build machines: it installs and
    removes programs. It presses the real buttons, against the real database and
    server, with a stand-in for Ollama so that no AI account is needed. Tailscale is
    the one part it cannot reach, because that needs somebody to sign in.

    Needs PowerShell 7, an administrator, and a desktop that nobody else is using.
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Installer,
    [string] $Screenshots = (Join-Path $PWD 'screenshots')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

$app = Join-Path $env:LOCALAPPDATA 'Programs\ADA'
$data = Join-Path $env:LOCALAPPDATA 'ADA'
$setup = Join-Path $app 'DataManager\ADA-MKII-DataManager.exe'
$server = 'http://localhost:5100'
$password = 'correct horse battery'
New-Item $Screenshots -ItemType Directory -Force | Out-Null

function Wait-For([string] $What, [int] $Seconds, [scriptblock] $Condition) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) {
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 300
    }
    Save-Screen 'failure'
    throw "Timed out waiting for: $What. Status: $(Get-Status)"
}

function Save-Screen([string] $Name) {
    $area = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [Drawing.Bitmap]::new($area.Width, $area.Height)
    $canvas = [Drawing.Graphics]::FromImage($image)
    $canvas.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size)
    $image.Save((Join-Path $Screenshots "$Name.png"))
    $canvas.Dispose()
    $image.Dispose()
}

function Find-Control([string] $Property, [string] $Value) {
    $window = [Windows.Automation.AutomationElement]::RootElement.FindFirst(
        'Children', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'ADA Setup'))
    if ($window) {
        $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::"${Property}Property", $Value)
        $window.FindFirst('Descendants', $condition)
    }
}

function Get-Status {
    $control = Find-Control 'AutomationId' 'Status'
    if ($control) { $control.Current.Name }
}

function Wait-Control([string] $Id, [int] $Seconds = 20) {
    Wait-For "the control $Id" $Seconds {
        $control = Find-Control 'AutomationId' $Id
        if ($control -and $control.Current.IsEnabled -and -not $control.Current.IsOffscreen) { $control }
    }
}

function Push-Button([string] $Id) {
    (Wait-Control $Id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-Text([string] $Id, [string] $Text) {
    (Wait-Control $Id).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($Text)
}

function Install-Ada {
    $process = Start-Process $Installer '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=install.log' -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        Get-Content install.log -Tail 40
        throw "The installer ended with $($process.ExitCode)."
    }
}

function Assert([string] $What, [bool] $Holds) {
    if (-not $Holds) { throw "Not as expected: $What" }
    Write-Host "ok   $What"
}

# A stand-in for Ollama: one model, which says the same thing every time.
$ollama = Start-Job {
    $listener = [Net.HttpListener]::new()
    $listener.Prefixes.Add('http://localhost:11434/')
    $listener.Start()
    while ($true) {
        $context = $listener.GetContext()
        $body = [IO.StreamReader]::new($context.Request.InputStream).ReadToEnd()
        $type = 'application/json'
        if ($context.Request.Url.AbsolutePath -eq '/v1/models') {
            $reply = '{"object":"list","data":[{"id":"stand-in","object":"model"}]}'
        }
        elseif ($body -match '"stream"\s*:\s*true') {
            $type = 'text/event-stream'
            $chunk = '{"id":"1","object":"chat.completion.chunk","created":1,"model":"stand-in","choices":[{"index":0,"delta":{"role":"assistant","content":"Good evening from the stand-in."},"finish_reason":null}]}'
            $end = '{"id":"1","object":"chat.completion.chunk","created":1,"model":"stand-in","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}'
            $reply = "data: $chunk`n`ndata: $end`n`ndata: [DONE]`n`n"
        }
        else {
            $reply = '{"id":"1","object":"chat.completion","created":1,"model":"stand-in","choices":[{"index":0,"message":{"role":"assistant","content":"hello"},"finish_reason":"stop"}]}'
        }
        $bytes = [Text.Encoding]::UTF8.GetBytes($reply)
        $context.Response.ContentType = $type
        $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
        $context.Response.Close()
    }
}

# Visual Studio brings its own copy of the database, which a home PC does not have.
Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' |
    Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -match 'SQL Server \d+ LocalDB' } |
    ForEach-Object { Start-Process msiexec.exe "/x $($_.PSChildName) /qn /norestart" -Wait }

# --- A new PC ---------------------------------------------------------------

Install-Ada
Assert 'nothing runs before setup' (-not (Get-Process 'ADA-MKII-Server' -ErrorAction Ignore))

Start-Process $setup '--setup'
Wait-Control 'ServerButton' | Out-Null
Save-Screen '1-server'
Push-Button 'ServerButton'

Wait-Control 'Username' 240 | Out-Null
Set-Text 'DisplayName' 'Sam'
Set-Text 'Username' 'sam'
Set-Text 'Password' 'short'
Set-Text 'PasswordAgain' 'short'
Push-Button 'AccountButton'
Wait-For 'a short password to be refused' 10 { (Get-Status) -match 'at least 8' } | Out-Null
Set-Text 'Password' $password
Set-Text 'PasswordAgain' $password
Save-Screen '2-account'
Push-Button 'AccountButton'

Wait-Control 'AiButton' | Out-Null
Save-Screen '3-ai'
Push-Button 'AiButton'
Wait-For 'a missing key to be noticed' 10 { (Get-Status) -match 'Paste your Groq key' } | Out-Null
(Find-Control 'Name' 'Ollama').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Push-Button 'AiButton'

Wait-Control 'PhoneButton' 60 | Out-Null
Save-Screen '4-phone'
Push-Button 'SkipPhoneButton'
Wait-Control 'OpenAppButton' | Out-Null
Save-Screen '5-ready'

# --- Using it ---------------------------------------------------------------

function Connect-Ada {
    $body = @{ username = 'sam'; password = $password } | ConvertTo-Json
    $login = Invoke-RestMethod "$server/api/auth/login" -Method Post -Body $body -ContentType 'application/json'
    @{ Authorization = "Bearer $($login.token)" }
}

$token = Connect-Ada
$chat = Invoke-RestMethod "$server/api/chat" -Method Post -Headers $token -ContentType 'application/json' -Body '{"message":"Good evening"}'
Assert 'she answers through the AI service chosen in setup' ("$chat" -match 'Good evening from the stand-in')

Invoke-RestMethod "$server/api/notes" -Method Post -Headers $token -ContentType 'application/json' -Body '{"title":"Kept","content":"Across updates"}' | Out-Null

Assert 'the phone page is served' ((Invoke-WebRequest "$server/phone").Content -match 'Download ADA')
$package = Join-Path ([IO.Path]::GetTempPath()) 'downloaded.apk'
Invoke-WebRequest "$server/phone/ADA.apk" -OutFile $package
Assert 'the phone gets the app that was installed' ((Get-FileHash $package).Hash -eq (Get-FileHash (Join-Path $app 'Phone\ADA.apk')).Hash)

$listening = Get-NetTCPConnection -LocalPort 5100 -State Listen
Assert 'nothing outside this PC can reach the server directly' (-not ($listening.LocalAddress | Where-Object { $_ -notin '127.0.0.1', '::1' }))
Assert 'the server keeps a log' (Test-Path (Join-Path $data 'logs\server-*.log'))
Assert 'the server has no window' ((Get-Process 'ADA-MKII-Server').MainWindowHandle -eq 0)

Push-Button 'OpenAppButton'
Start-Sleep 12
Save-Screen '6-app'
Assert 'the Windows app runs' ([bool](Get-Process 'ADA-MKII-UI' -ErrorAction Ignore))

Start-Process (Join-Path $app 'Companion\ADA-MKII-Companion.exe')
Start-Sleep 5
Save-Screen '7-companion'
Assert 'the companion runs' ([bool](Get-Process 'ADA-MKII-Companion' -ErrorAction Ignore))

# --- Signing in to Windows again, and updating ------------------------------

$startup = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').'ADA server'
Assert 'the server starts with Windows' ($startup -eq "`"$setup`" --start-server")

Install-Ada
Assert 'an update stops what was running' (-not (Get-Process 'ADA-MKII-*' -ErrorAction Ignore))

# Not -Wait, which would also wait for the server that this starts.
$starting = Start-Process $setup '--start-server' -PassThru
Assert 'signing in to Windows starts the server' ($starting.WaitForExit(60000))
Assert 'the server comes back by itself' ((Invoke-RestMethod "$server/health").status -eq 'ok')

Start-Process $setup '--setup'
Wait-Control 'PhoneButton' 60 | Out-Null
$token = Connect-Ada
$notes = Invoke-RestMethod "$server/api/notes" -Headers $token
Assert 'notes survive an update' (($notes | ConvertTo-Json -Depth 5) -match 'Across updates')

# --- Removing it ------------------------------------------------------------

Start-Process (Join-Path $app 'unins000.exe') '/VERYSILENT /SUPPRESSMSGBOXES' -Wait
Wait-For 'the programs to be removed' 30 { -not (Test-Path $setup) } | Out-Null
Assert 'uninstalling stops the server' (-not (Get-Process 'ADA-MKII-*' -ErrorAction Ignore))
Assert 'uninstalling removes it from startup' (-not (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').PSObject.Properties['ADA server'])
Assert 'uninstalling keeps what she knows' (Test-Path (Join-Path $data 'server.json'))

# The guide's way of deleting that too, in the PowerShell that Windows comes with.
$guide = Get-Content (Join-Path $PSScriptRoot '..\PC-AND-PHONE.md') | Where-Object { $_ -match '^\$db = |^Remove-Item ' }
powershell.exe -NoProfile -Command ($guide -join '; ')
Assert 'the guide deletes everything else' (($guide.Count -eq 2) -and -not (Test-Path $data) -and -not (Test-Path (Join-Path $env:USERPROFILE 'Ada.mdf')))

Stop-Job $ollama
