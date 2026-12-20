# Builds Hustle by Ear and copies it into the game's BepInEx plugins folder.
# Close the game first: the DLL is locked while it runs.
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"
& "$env:DOTNET_ROOT\dotnet.exe" build "$PSScriptRoot\HustleByEar.csproj" -c Release -nologo -v q
$dest = 'C:\Program Files (x86)\Steam\steamapps\common\Scam With Your Friends\BepInEx\plugins\HustleByEar'
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item "$PSScriptRoot\bin\Release\netstandard2.1\HustleByEar.dll" $dest -Force
Write-Output "Deployed to $dest"
