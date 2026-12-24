param(
    [string]$DataDir = "Y:\ORHAN\Ynode.Claude.Data\gen0",   # engine exe, data and logs (outside git)
    [int]$Affinity = 0xC,          # CPU mask: 0x3 = core 0 (logical 0,1), 0xC = core 1 (logical 2,3)
    [int]$Seed = 1000,             # first seed; every chunk uses the next one
    [string]$Name = "core1",       # data file: gen0_<Name>.txt
    [int]$ChunkGames = 200,        # games per engine run (a crash loses at most the game in progress)
    [int]$Nodes = 5000,
    [switch]$WaitForMatch          # start only after cutechess-cli has exited
)

# Generation 0 self-play data for Ynode.Claude's own NNUE. Runs until stopped (close the window
# or stop the process); appends to the data file, so it can be started again at any time with a new seed.
# The script lives in the repository; the engine copy, the data and the logs stay in $DataDir
# (never commit data files).

$exe = Join-Path $DataDir "Ynode.Claude.exe"
$data = Join-Path $DataDir "gen0_$Name.txt"
$log = Join-Path $DataDir "gen0_$Name.log"

if ($WaitForMatch) {
    while (Get-Process -Name "cutechess-cli" -ErrorAction SilentlyContinue) { Start-Sleep 30 }
}

for ($s = $Seed; ; $s++) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.UseShellExecute = $false
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.ProcessorAffinity = [IntPtr]$Affinity
    $p.PriorityClass = "BelowNormal"
    $p.StandardInput.WriteLine("datagen $data $ChunkGames $Nodes $s")
    $p.StandardInput.WriteLine("quit")
    while (($line = $p.StandardOutput.ReadLine()) -ne $null) {
        Add-Content -Path $log -Value ("{0:dd.MM HH:mm} seed {1} {2}" -f (Get-Date), $s, $line)
    }
    $p.WaitForExit()
}
