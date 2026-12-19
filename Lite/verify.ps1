param([ValidateSet('BuildLite','BuildLiteNext','BuildRelease')][string]$Destination='BuildLite',[switch]$Snapshots)
$ErrorActionPreference='Stop'
Push-Location "$PSScriptRoot/.."
try {
    $fx="$env:windir/Microsoft.NET/Framework64/v4.0.30319"
    $csc=(Get-ChildItem "$env:ProgramFiles/dotnet/sdk/*/Roslyn/bincore/csc.dll"|Sort-Object LastWriteTime -Descending|Select-Object -First 1).FullName
    $refs='mscorlib','System','System.Core','System.Numerics','System.Numerics.Vectors'|ForEach-Object {"/r:$fx/$_.dll"}
    $src=(Get-ChildItem Assets/Kuaizi/*.cs,Assets/Composition.cs,Assets/RimeSession.cs,Assets/Chatbox.cs).FullName
    New-Item -ItemType Directory -Force obj/Tests|Out-Null
    foreach($suite in 'ChatboxTests','SlipTests','Compose','RimeTests'){
        $exe="$pwd/obj/Tests/$suite.exe"
        dotnet $csc /nologo /optimize /platform:x64 /target:exe /out:$exe $refs $src "Tests/$suite.cs"
        if($LASTEXITCODE){throw "Compile $suite failed"}
        & $exe
        if($LASTEXITCODE){throw "$suite failed"}
    }
    foreach($mode in '-verify-radial','-verify-tray','-verify-engines','-verify-features','-verify','-verify-http'){
        $arguments=@($mode)
        if($Snapshots){$arguments+='-snapshots'}
        $p=Start-Process "$pwd/$Destination/SparrowChat.exe" -WindowStyle Hidden -PassThru -Wait -ArgumentList $arguments
        if($p.ExitCode){throw "$mode failed, see $Destination/Lite.log"}
        Write-Output "$mode passed"
    }
}finally{Pop-Location}
