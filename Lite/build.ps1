param([ValidateSet('BuildLite','BuildLiteNext','Both','BuildRelease')][string]$Destination='BuildLite')
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$out="$pwd/obj/Lite"
New-Item -ItemType Directory -Force $out | Out-Null
if(!(Test-Path Assets/StreamingAssets/VRRime/VRCompose.exe)){throw 'Run Tools/Rime/install.py first'}
$fx="$env:windir/Microsoft.NET/Framework64/v4.0.30319"
$csc=(Get-ChildItem "$env:ProgramFiles/dotnet/sdk/*/Roslyn/bincore/csc.dll"|Sort-Object LastWriteTime -Descending|Select-Object -First 1).FullName
$refs='mscorlib','System','System.Core','System.Net.Http','System.Security','System.Runtime.Serialization','System.Xml','System.Drawing','System.Windows.Forms','System.Numerics','System.Numerics.Vectors'|ForEach-Object {"/r:$fx/$_.dll"}
$glide=(Get-ChildItem Assets/Kuaizi/*.cs).FullName
dotnet $csc /nologo /optimize /target:library /out:"$out/SparrowGlide.dll" $refs $glide
if($LASTEXITCODE){throw 'Glide library compile failed'}
$files=(Get-ChildItem Lite/*.cs,Assets/Chatbox.cs,Assets/Composition.cs,Assets/RimeSession.cs,Assets/OpenVR/openvr_api.cs).FullName
$flavor=if($Destination -eq 'BuildRelease'){'/define:SPARROW_RELEASE'}else{'/define:SPARROW_PREVIEW'}
dotnet $csc $flavor /nologo /optimize /unsafe /platform:x64 /target:winexe /win32icon:Lite/SparrowChat.ico /resource:Lite/SparrowChat.ico,SparrowChat.ico /out:"$out/SparrowChat.exe" /r:"$out/SparrowGlide.dll" $refs $files
if($LASTEXITCODE){throw 'Compile failed'}
dotnet $csc /nologo /optimize /unsafe /platform:x64 /target:exe /out:"$out/PinyinMetrics.exe" $refs Lite/Monitor/Record.cs
if($LASTEXITCODE){throw 'Monitor compile failed'}
$oldSdk=$env:SPARROW_RIME_SDK
if(!$oldSdk -and (Test-Path ../work/rime-bin/dist/include/rime_api.h)){
    $env:SPARROW_RIME_SDK=(Resolve-Path ../work/rime-bin/dist).Path
}
$rebuildBridge=[bool]$env:SPARROW_RIME_SDK
try { & "$PSScriptRoot/compile-native.cmd" obj\Lite } finally { $env:SPARROW_RIME_SDK=$oldSdk }
if($LASTEXITCODE){throw 'Native compile failed'}
$targets=if($Destination -eq 'Both'){'BuildLite','BuildLiteNext'}else{$Destination}
foreach($dirName in $targets){
    $target="$pwd/$dirName"
    New-Item -ItemType Directory -Force "$target/Data/SteamVR" | Out-Null
    foreach($dir in 'VRRime','Kuaizi'){
        robocopy "Assets/StreamingAssets/$dir" "$target/Data/$dir" /E /XF *.meta *.gram keyboard.vrmanifest /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
        if($LASTEXITCODE -gt 7){throw "Copy $dir"}
    }
    Copy-Item $glide "$target/Data/Kuaizi"
    $engine="$target/Data/VRRime"
    if($rebuildBridge){Copy-Item "$out/VRCompose.exe" $engine}
    elseif(![Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$engine/VRCompose.exe")).Contains('ready light ')){
        throw 'Outdated VRCompose. Rerun Tools/Rime/install.py or configure SPARROW_RIME_SDK.'
    }
    $default="$engine/build/default.yaml"
    [IO.File]::WriteAllText($default,[IO.File]::ReadAllText($default).Replace('schema: vrwx','schema: vrwl'),[Text.UTF8Encoding]::new($false))
    $yaml=[IO.File]::ReadAllText("$engine/build/vrwx.schema.yaml")
    # Let Rime suggest words for initial-only radial gestures in both schemas.
    $yaml=$yaml.Replace('enable_completion: false','enable_completion: true')
    [IO.File]::WriteAllText("$engine/build/vrwx.schema.yaml",$yaml,[Text.UTF8Encoding]::new($false))
    $light=($yaml -replace '(?ms)^grammar:\r?\n.*?(?=^\S)','').Replace('schema_id: vrwx','schema_id: vrwl')
    if(!$light.Contains('schema_id: vrwl') -or $light.Contains('grammar:')){throw 'Unexpected Rime schema'}
    [IO.File]::WriteAllText("$engine/build/vrwl.schema.yaml",$light,[Text.UTF8Encoding]::new($false))
    Copy-Item "$out/WindowsPinyin.exe" $engine
    if($dirName -eq 'BuildRelease' -and ((Test-Path "$engine/*.gram") -or (Test-Path "$target/Data/Ice"))){throw 'Use a clean release directory'}
    Copy-Item Lite/GoogleSpeech-LICENSE.txt,Lite/CheckNetwork.cmd,Assets/Plugins/x86_64/openvr_api.dll,Assets/StreamingAssets/OpenVR-LICENSE.txt $target
    Copy-Item Lite/TabIcon.png "$target/Data/SteamVR"
    if($dirName -eq 'BuildRelease'){
        Copy-Item Lite/keyboard.vrmanifest $target
        Copy-Item Lite/actions.json,Lite/touch.json "$target/Data/SteamVR"
    }else{
        # A separate session-only overlay. Keep the wake action away from the movement axes.
        $utf8=[Text.UTF8Encoding]::new($false)
        # Discard only the generated preview manifest from pre-isolation test builds.
        $stale=Join-Path $target 'keyboard.vrmanifest'
        if(Test-Path -LiteralPath $stale){
            $previous=Get-Content -LiteralPath $stale -Raw -Encoding UTF8 | ConvertFrom-Json
            if($previous.applications.Count -ne 1 -or $previous.applications[0].app_key -ne 'local.sparrowchat.preview'){
                throw "Unexpected application manifest in preview directory: $stale"
            }
            Remove-Item -LiteralPath $stale
        }
        $actions=Get-Content Lite/actions.json -Raw -Encoding UTF8 | ConvertFrom-Json
        $actions.actions=@($actions.actions | Where-Object { $_.name -ne '/actions/typing/in/leftclick' })
        foreach($entry in $actions.localization){$entry.PSObject.Properties.Remove('/actions/typing/in/leftclick')}
        $actionsJson=($actions|ConvertTo-Json -Depth 16).Replace('/actions/global/in/toggle','/actions/global/in/leftclick')
        $touch=Get-Content Lite/touch.json -Raw -Encoding UTF8 | ConvertFrom-Json
        $touch.name='SparrowChat Preview Touch'
        $touch.description='Press the left stick to toggle the preview keyboard'
        $stick=$touch.bindings.'/actions/typing'.sources | Where-Object {$_.path -eq '/user/hand/left/input/joystick'}
        $stick.inputs.PSObject.Properties.Remove('click')
        $touch.bindings.'/actions/global'.sources=@(@{
            path=$stick.path;mode='button';inputs=@{click=@{output='/actions/global/in/leftclick'}}},
            @{path='/user/hand/right/input/joystick';mode='button';inputs=@{click=@{output='/actions/global/in/voice'}}}
        )
        [IO.File]::WriteAllText("$target/Data/SteamVR/actions.json",$actionsJson,$utf8)
        [IO.File]::WriteAllText("$target/Data/SteamVR/touch.json",($touch|ConvertTo-Json -Depth 16),$utf8)
    }
    foreach($file in 'SparrowGlide.dll','PinyinMetrics.exe','PinyinD3D.dll','SparrowOcr.dll','SparrowIme.dll','SparrowChat.exe'){
        Copy-Item -LiteralPath "$out/$file" -Destination $target
    }
}
$global:LASTEXITCODE=0
