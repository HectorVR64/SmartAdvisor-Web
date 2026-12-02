<#
  Smart Academic Advisor - Parcial 4: Azure Logic App (Consumption)
  Requisito: haber corrido antes desplegar-azure.ps1 (existen el grupo y la Function App).
  Ejecuta DESDE la carpeta que contiene SmartAdvisor.sln:   .\desplegar-logicapp.ps1
#>
$sufijo    = "jcperez"
$grupo     = "rg-smart-advisor"
$ubicacion = "northcentralus"
$funcApp   = "func-advisor-$sufijo"
$webApp    = "web-advisor-$sufijo"
$logicApp  = "logic-advisor-$sufijo"
$ErrorActionPreference = "Stop"
function Paso($t) { Write-Host "`n=== $t ===" -ForegroundColor Cyan }

Paso "Extensión de Logic Apps para az"
az extension add --name logic --upgrade --only-show-errors

Paso "Publicar de nuevo la Function (incluye las funciones del sistema experto)"
Push-Location SmartAdvisor.Functions
func azure functionapp publish $funcApp
Pop-Location

Paso "Crear la Logic App con el flujo nuevo alumno -> trayectoria -> plan"
$def = Get-Content logicapp\workflow.json -Raw | ConvertFrom-Json
$def.parameters.urlFunciones.defaultValue = "https://$funcApp.azurewebsites.net"
$tmp = Join-Path $env:TEMP "workflow-advisor.json"
$def | ConvertTo-Json -Depth 30 | Set-Content $tmp -Encoding utf8
az logic workflow create --resource-group $grupo --location $ubicacion --name $logicApp --definition $tmp -o table

Paso "Obtener la URL del disparador HTTP"
$sub = az account show --query id -o tsv
$uri = "https://management.azure.com/subscriptions/$sub/resourceGroups/$grupo/providers/Microsoft.Logic/workflows/$logicApp/triggers/NuevoAlumno/listCallbackUrl?api-version=2016-06-01"
$url = az rest --method post --uri $uri --query value -o tsv

Paso "Conectar el sitio con la Logic App"
az webapp config appsettings set --name $webApp --resource-group $grupo --settings "LogicApp__Url=$url" -o table

Paso "Listo"
Write-Host "Logic App: $logicApp  (portal.azure.com -> Historial de ejecuciones)"
Write-Host "En el sitio: Automatización -> Disparar flujo -> origen 'Azure Logic App'."
