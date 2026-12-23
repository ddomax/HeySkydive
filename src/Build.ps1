$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $d="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
    & "$d\csc.exe" /codepage:65001 /nologo /platform:x64 /optimize+ /target:winexe /r:"$d\WPF\UIAutomationClient.dll" /r:"$d\WPF\UIAutomationTypes.dll" /r:"$d\WPF\WindowsBase.dll" /r:System.Drawing.dll /out:Wake.exe src\WaveformMonitor.cs src\Wake.cs src\Session.cs
    if($LASTEXITCODE){throw "Wake build failed"}
    & "$d\csc.exe" /codepage:65001 /nologo /platform:x64 /optimize+ /target:winexe /r:sherpa-onnx.dll /r:NAudio.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /out:HeySkydive.exe src\HeySkydive.cs src\CaptureHealth.cs src\VisibleModeMenu.cs src\Session.cs src\Detector.cs
    if($LASTEXITCODE){throw "Listener build failed"}
}finally{Pop-Location}
