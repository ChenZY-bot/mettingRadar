$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$name = 'sherpa-onnx-streaming-zipformer-small-ctc-zh-int8-2025-04-01'
if (Test-Path model) { throw 'model already exists. Check its contents before installing.' }
if (!(Test-Path model.tar.bz2)) {
    curl.exe -fSL --retry 2 "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/$name.tar.bz2" -o model.tar.bz2
    if ($LASTEXITCODE) { throw 'Download failed. Remove the partial archive before retrying.' }
}
if ((Get-FileHash model.tar.bz2 -Algorithm SHA256).Hash -ne 'B3B309F7CE4A737195FCC6963EA19B0653A7D3401580AF5AE0D3E284CBB71F0B') { throw 'Unexpected archive hash' }
if (Test-Path $name) { throw 'Extraction directory already exists' }
tar.exe xf model.tar.bz2
if ($LASTEXITCODE) { throw 'Extraction failed' }
Rename-Item -LiteralPath $name -NewName model
