# Actualiza el indice del manual con Word y escribe PAGINAS=<n>. Lo llama generar.mjs.
# Abre su propia instancia de Word y cierra solo esa. Sin tildes: PowerShell 5.1 lee este archivo como ANSI.
param([Parameter(Mandatory = $true)][string]$Archivo)
$ErrorActionPreference = 'Stop'
$word = $null
$doc = $null
try {
    $word = New-Object -ComObject Word.Application
    $word.Visible = $false
    $word.DisplayAlerts = 0
    $doc = $word.Documents.Open($Archivo, $false, $false, $false)
    $doc.Repaginate()
    foreach ($i in 1..2) { foreach ($t in $doc.TablesOfContents) { $t.Update() } ; $doc.Repaginate() }
    $n = $doc.ComputeStatistics(2)
    $doc.Save()
    Write-Output "PAGINAS=$n"
}
finally {
    if ($doc) { $doc.Close(0) }
    if ($word) { $word.Quit(); [void][Runtime.InteropServices.Marshal]::ReleaseComObject($word) }
}
