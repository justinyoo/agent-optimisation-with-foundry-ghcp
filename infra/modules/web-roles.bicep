// App module: roles of the web Container App's system-assigned identity (README.md, "RBAC").
// Role definitions are resolved by display name with roleDefinitions(); no role GUIDs.
// principalId is a module parameter so the assignment names can include it: a recreated app
// gets a new principal and therefore new assignments instead of RoleAssignmentUpdateNotPermitted.
targetScope = 'resourceGroup'

@description('Principal ID of the web Container App system-assigned identity.')
param principalId string

@description('Foundry account name (ejected output AZURE_AI_ACCOUNT_NAME).')
param foundryAccountName string

@description('Foundry project name (ejected output AZURE_AI_PROJECT_NAME).')
param foundryProjectName string

@description('Container registry the web app pulls from (the ejected registry, shared with the agent).')
param registryName string

@description('Registry pull role for the registry permissions mode.')
@allowed([
  'AcrPull'
  'Container Registry Repository Reader'
])
param registryPullRoleName string = 'AcrPull'

@description('Application Insights component name (ejected monitoring output).')
param applicationInsightsName string

var foundryAgentConsumerRoleName = 'Foundry Agent Consumer'
var foundryUserRoleName = 'Foundry User'
var monitoringMetricsPublisherRoleName = 'Monitoring Metrics Publisher'

resource foundryAccount 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: foundryAccountName

  resource project 'projects' existing = {
    name: foundryProjectName
  }
}

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = {
  name: registryName
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: applicationInsightsName
}

// Web identity -> Foundry project: Foundry Agent Consumer (invoke the agent endpoint).
resource webAgentConsumer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundryAccount::project.id, principalId, foundryAgentConsumerRoleName)
  scope: foundryAccount::project
  properties: {
    roleDefinitionId: roleDefinitions(foundryAgentConsumerRoleName).id
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

// Web identity -> Foundry account: Foundry User (active endpoint selector and version metadata).
resource webFoundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundryAccount.id, principalId, foundryUserRoleName)
  scope: foundryAccount
  properties: {
    roleDefinitionId: roleDefinitions(foundryUserRoleName).id
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

// Web identity -> container registry: image pull for registries[].identity = 'system'.
resource webRegistryPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, principalId, registryPullRoleName)
  scope: registry
  properties: {
    roleDefinitionId: roleDefinitions(registryPullRoleName).id
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

// Web identity -> Application Insights: Monitoring Metrics Publisher (Entra ID telemetry ingestion).
resource webMetricsPublisher 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(appInsights.id, principalId, monitoringMetricsPublisherRoleName)
  scope: appInsights
  properties: {
    roleDefinitionId: roleDefinitions(monitoringMetricsPublisherRoleName).id
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}
