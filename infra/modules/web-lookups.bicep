// App module: reads properties of existing (ejected) resources for the web app.
// resources.bicep cannot read them itself: the names are outputs of the ejected modules, and
// Bicep only reads properties of an `existing` resource whose name is known at deployment
// start (BCP307). Here the names are module parameters, so they are known.
targetScope = 'resourceGroup'

@description('Application Insights component name (from the ejected monitoring output).')
param applicationInsightsName string

@description('Container registry name (from the ejected output AZURE_CONTAINER_REGISTRY_RESOURCE_ID).')
param registryName string

resource component 'Microsoft.Insights/components@2020-02-02' existing = {
  name: applicationInsightsName
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = {
  name: registryName
}

@description('Application Insights connection string. Secure, so it stays out of deployment outputs and the azd environment.')
@secure()
output applicationInsightsConnectionString string = component.properties.ConnectionString

@description('Registry pull role for the registry permissions mode: AbacRepositoryPermissions ignores AcrPull.')
output registryPullRoleName 'AcrPull' | 'Container Registry Repository Reader' = registry.properties.roleAssignmentMode == 'AbacRepositoryPermissions'
  ? 'Container Registry Repository Reader'
  : 'AcrPull'
