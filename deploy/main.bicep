// Hosting for the web demo: one App Service plan on the free Linux tier and one web app on it.
// Nothing else is created. The free tier has no custom domain, no always-on and a daily CPU quota,
// which is enough for a replay-first demo.
//
// Deploy with:
//   az group create --name <resource-group> --location <region>
//   az deployment group create --resource-group <resource-group> --template-file deploy/main.bicep --parameters appName=<globally-unique-name>
//
// The hosted model key for live mode is added afterwards as the application setting GROQ_API_KEY,
// by hand, in the portal or with az webapp config appsettings set. It is never part of this file.
// Redeploying this template resets the app settings to the list below, so add the key again afterwards.

targetScope = 'resourceGroup'

@description('Globally unique name of the web app; it becomes <appName>.azurewebsites.net.')
@minLength(2)
@maxLength(60)
param appName string

@description('Region for the plan and the app.')
param location string = resourceGroup().location

@description('Name of the App Service plan.')
param planName string = '${appName}-plan'

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: planName
  location: location
  kind: 'linux'
  sku: {
    name: 'F1'
    tier: 'Free'
    size: 'F1'
    family: 'F'
    capacity: 1
  }
  properties: {
    reserved: true
  }
}

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  kind: 'app,linux'
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      // The package holds several assemblies, so the platform is told which one starts the site.
      appCommandLine: 'dotnet Oversight.Web.dll'
      alwaysOn: false
      http20Enabled: true
      webSocketsEnabled: true
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: [
        {
          name: 'ASPNETCORE_ENVIRONMENT'
          value: 'Production'
        }
        {
          name: 'Oversight__ResultsPath'
          value: '/home/site/wwwroot/results'
        }
        {
          name: 'Oversight__BudgetStatePath'
          value: '/home/budget-state.json'
        }
      ]
    }
  }
}

output webAppName string = app.name
output url string = 'https://${app.properties.defaultHostName}'
