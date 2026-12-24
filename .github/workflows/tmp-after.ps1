$ErrorActionPreference='Continue'
Add-Type -AssemblyName System.Drawing
Get-ChildItem screenshots/*.png | % {
  $i=[Drawing.Image]::FromFile($_.FullName); $w=900; $h=[int]($i.Height*$w/$i.Width)
  $b=[Drawing.Bitmap]::new($i,$w,$h); $m=[IO.MemoryStream]::new(); $b.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg)
  "IMG $($_.Name)"; [Convert]::ToBase64String($m.ToArray()) }
"--- state after the test"
Get-Process ADA-MKII-* -ErrorAction Ignore | % { "$($_.Name) $($_.Id) $($_.StartTime)" }
Get-Content "$env:LOCALAPPDATA\ADA\logs\*.log" -Tail 60
Get-WinEvent -FilterHashtable @{LogName='Application';Level=2;StartTime=(Get-Date).AddMinutes(-10)} -ErrorAction Ignore | Select -First 5 | % Message
"--- update from an older database"
dotnet tool install --global dotnet-ef | Select -Last 1
$env:ASPNETCORE_ENVIRONMENT='Development'
dotnet ef database update AccountsAndPerUserData --project ADA-MKII-Data --startup-project ADA-MKII-Server | Select -Last 3
$env:ASPNETCORE_ENVIRONMENT=''
Start-Process ./ADA-Setup.exe '/VERYSILENT /SUPPRESSMSGBOXES' -Wait
$d="$env:LOCALAPPDATA\ADA"; mkdir $d -Force | Out-Null
'{"ConnectionStrings":{"Ada":"Server=(localdb)\\MSSQLLocalDB;Database=Ada;Trusted_Connection=True;TrustServerCertificate=True"}}' | Set-Content "$d\server.json"
Start-Process "$env:LOCALAPPDATA\Programs\ADA\DataManager\ADA-MKII-DataManager.exe" '--setup'
Start-Sleep 25
(Invoke-WebRequest http://localhost:5100/health).Content
Get-ChildItem $d -Recurse | % { "$($_.Name) $($_.Length)" }
powershell -NoProfile -Command "`$c=New-Object Data.SqlClient.SqlConnection 'Server=(localdb)\MSSQLLocalDB;Database=Ada;Integrated Security=True';`$c.Open();`$q=`$c.CreateCommand();`$q.CommandText='select count(*) from __EFMigrationsHistory';'migrations '+`$q.ExecuteScalar()"
Get-Content "$d\server.json"
