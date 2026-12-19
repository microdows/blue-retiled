$session = New-Object -ComObject Microsoft.Update.Session
$searcher = $session.CreateUpdateSearcher()
$result = $searcher.Search("IsInstalled=0")
Write-Host "Result code: $($result.ResultCode)"
Write-Host "Updates found: $($result.Updates.Count)"
foreach ($update in $result.Updates) {
    Write-Host "- $($update.Title)"
}