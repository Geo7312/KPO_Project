param(
    [string]$ResultsDirectory = 'TestResults',
    [string]$OutputPath = 'artifacts/test-report.html'
)
$ErrorActionPreference = 'Stop'
$file = Get-ChildItem -LiteralPath $ResultsDirectory -Filter 'tests.trx' |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if (-not $file) { throw 'TRX report was not generated.' }
[xml]$result = Get-Content -Raw -LiteralPath $file.FullName
$counts = $result.TestRun.ResultSummary.Counters
$coverageFile = Get-ChildItem -LiteralPath $ResultsDirectory -Filter 'coverage.cobertura.xml' -Recurse |
    Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
$coverageText = 'Данные покрытия отсутствуют.'
if ($coverageFile) {
    [xml]$coverage = Get-Content -Raw -LiteralPath $coverageFile.FullName
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $lines = 100 * [double]::Parse($coverage.coverage.'line-rate', $culture)
    $branches = 100 * [double]::Parse($coverage.coverage.'branch-rate', $culture)
    $coverageText = 'Покрытие строк: {0:N2}%. Покрытие ветвей: {1:N2}%.' -f $lines, $branches
}
function Escape-Html([string]$Value) { [Net.WebUtility]::HtmlEncode($Value) }
$rows = foreach ($test in $result.TestRun.Results.UnitTestResult) {
    $fields = @($test.testName, $test.outcome, $test.duration, $test.Output.ErrorInfo.Message) |
        ForEach-Object { '<td>' + (Escape-Html $_) + '</td>' }
    '<tr>' + ($fields -join '') + '</tr>'
}
$content = @"
<!doctype html>
<html lang="ru"><meta charset="utf-8"><title>RepairDesk — отчёт о тестировании</title>
<style>body{font:16px system-ui;margin:2rem;color:#17283a}table{border-collapse:collapse;width:100%}td,th{padding:.5rem;border:1px solid #d5dce3;text-align:left}th{background:#e8eef5}td:last-child{white-space:pre-wrap}</style>
<h1>RepairDesk — отчёт о тестировании</h1>
<p>Всего: $($counts.total). Пройдено: $($counts.passed). Ошибок: $($counts.failed). Не исполнено: $($counts.notExecuted).</p>
<p>$coverageText</p>
<table><thead><tr><th>Тест</th><th>Исход</th><th>Время</th><th>Сообщение об ошибке</th></tr></thead>
<tbody>$($rows -join [Environment]::NewLine)</tbody></table>
</html>
"@
$folder = Split-Path -Parent $OutputPath
if ($folder) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
$content | Set-Content -LiteralPath $OutputPath -Encoding utf8
