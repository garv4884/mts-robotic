$ErrorActionPreference = "Continue"

$dotnet = "C:\Program Files\dotnet\dotnet.exe"
$csc = "D:\Unity Editor\6000.4.0f1\Editor\Data\DotNetSdkRoslyn\csc.dll"

$dag = (Get-ChildItem -Path "Library\Bee\artifacts\*b0aE.dag" | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
if (-not $dag) {
    Write-Error "Could not find Bee artifacts directory in Library\Bee\artifacts\"
    exit 1
}

$assemblies = @(
    "Rokoko.rsp",
    "Assembly-CSharp.rsp",
    "RokokoEditor.rsp",
    "Assembly-CSharp-Editor.rsp"
)

$hasError = $false
foreach ($rsp in $assemblies) {
    $rspPath = Join-Path $dag $rsp
    if (Test-Path $rspPath) {
        Write-Host "Compiling $rsp..." -ForegroundColor Cyan
        $output = & $dotnet exec $csc "@$rspPath" 2>&1
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            Write-Host "FAILED: $rsp (Exit Code: $exitCode)" -ForegroundColor Red
            foreach ($line in $output) {
                Write-Host "  $line" -ForegroundColor Red
            }
            $hasError = $true
        } else {
            Write-Host "  OK: $rsp compiled cleanly (0 errors)" -ForegroundColor Green
        }
    }
}

if ($hasError) {
    Write-Host "`nCompilation encountered errors." -ForegroundColor Red
    exit 1
} else {
    Write-Host "`nAll assemblies compiled cleanly with 0 errors!" -ForegroundColor Green
    exit 0
}
