param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release')
. (Join-Path $PSScriptRoot 'common.ps1')
Push-Location -LiteralPath $ProjectRoot
try {
    Invoke-ZarekTool 'npm.cmd' @('--prefix', 'services/tiktok-connector', 'test')
    $testArguments = @('test', 'Zarek.Live.slnx', '-c', $Configuration, '--no-build', '--logger', 'console;verbosity=normal')
    if ($env:ZAREK_HOTFIX_NEURAL_TEST -ne '1') {
        $testArguments += @('--filter', 'TestCategory!=NeuralInference')
    }
    Invoke-ZarekTool 'dotnet.exe' $testArguments
} finally {
    Pop-Location
}
