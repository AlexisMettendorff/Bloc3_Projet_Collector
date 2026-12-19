<#
.SYNOPSIS
  Lance le scénario k6 « catalog-browse » dans le cluster et suit l'HPA de catalog-api pendant le test.
.EXAMPLE
  ./load-tests/run-load-test.ps1 -PeakRate 150
#>
param(
    [int] $PeakRate = 150,
    [switch] $Keep   # conserve le namespace load-testing (et donc l'ouverture réseau) après le test
)

$ErrorActionPreference = 'Stop'
$kubectl = (Get-Command kubectl -ErrorAction SilentlyContinue).Source
if (-not $kubectl) { $kubectl = Join-Path $env:USERPROFILE '.minikube\cache\windows\amd64\v1.35.0\kubectl.exe' }

function Invoke-Kubectl {
    & $kubectl @args
    if ($LASTEXITCODE -ne 0) { throw "kubectl $($args -join ' ') a échoué" }
}

$runner = Join-Path $PSScriptRoot 'k8s\k6-runner.yaml'
$job = Join-Path $PSScriptRoot 'k8s\k6-job.yaml'
$script = Join-Path $PSScriptRoot 'k6\catalog-browse.js'

Invoke-Kubectl apply -f $runner | Out-Null
Invoke-Kubectl delete job k6-catalog-browse -n load-testing --ignore-not-found --wait=true | Out-Null
Invoke-Kubectl delete configmap k6-scripts k6-config -n load-testing --ignore-not-found | Out-Null
Invoke-Kubectl create configmap k6-scripts -n load-testing "--from-file=catalog-browse.js=$script" | Out-Null
Invoke-Kubectl create configmap k6-config -n load-testing `
    '--from-literal=BASE_URL=http://catalog-api.collector.svc' "--from-literal=PEAK_RATE=$PeakRate" | Out-Null
Invoke-Kubectl apply -f $job | Out-Null

Write-Host "k6 lancé (pic : $PeakRate req/s). Suivi de l'HPA catalog-api toutes les 15 s :"
$start = Get-Date
do {
    Start-Sleep -Seconds 15
    $elapsed = [int]((Get-Date) - $start).TotalSeconds
    $hpa = & $kubectl get hpa catalog-api -n collector -o 'jsonpath={.status.currentMetrics[0].resource.current.averageUtilization}% CPU, {.status.currentReplicas} -> {.status.desiredReplicas} réplicas'
    Write-Host ("  t+{0,4}s  {1}" -f $elapsed, $hpa)
    # Pas de filtre jsonpath avec guillemets : Windows PowerShell 5.1 les retire en appelant kubectl
    $succeeded = & $kubectl get job k6-catalog-browse -n load-testing -o 'jsonpath={.status.succeeded}'
    $failed = & $kubectl get job k6-catalog-browse -n load-testing -o 'jsonpath={.status.failed}'
    $state = if ([int]"$succeeded" -ge 1) { 'Complete' } elseif ([int]"$failed" -ge 1) { 'Failed' } else { $null }
} while (-not $state)

Write-Host "`nRésultat du Job : $state`n"
& $kubectl logs job/k6-catalog-browse -n load-testing

if (-not $Keep) {
    Invoke-Kubectl delete -f $runner --ignore-not-found | Out-Null
    Write-Host "`nNamespace load-testing et ouverture réseau supprimés."
}
if ($state -notmatch 'Complete') { exit 1 }
