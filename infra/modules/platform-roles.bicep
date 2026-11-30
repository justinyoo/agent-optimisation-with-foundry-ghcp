// App module (not ejected): roles of the presenter and the Foundry account and project identities
// (README.md, "RBAC"). Role definitions are resolved by display name at deployment time
// with roleDefinitions(); no role GUIDs are copied.
targetScope = 'resourceGroup'

@description('Presenter (signed-in deployment principal) object ID. Empty skips the presenter roles.')
param principalId string = ''

@description('Presenter principal type.')
param principalType string = 'User'

@description('Foundry account name (ejected output AZURE_AI_ACCOUNT_NAME).')
param foundryAccountName string

@description('Foundry project name (ejected output AZURE_AI_PROJECT_NAME).')
param foundryProjectName string

@description('Application Insights resource ID in this resource group (ejected monitoring output). Empty skips the Application Insights roles.')
param applicationInsightsResourceId string = ''

var foundryProjectManagerRoleName = 'Foundry Project Manager'
var foundryUserRoleName = 'Foundry User'
var monitoringReaderRoleName = 'Monitoring Reader'

var hasPresenter = !empty(principalId)
var hasAppInsights = !empty(applicationInsightsResourceId)

resource foundryAccount 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: foundryAccountName

  resource project 'projects' existing = {
    name: foundryProjectName
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = if (hasAppInsights) {
  name: last(split(applicationInsightsResourceId, '/'))
}

// Presenter -> Foundry account: Foundry Project Manager (deploy agents, run Agent Insights).
resource presenterProjectManager 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (hasPresenter) {
  name: guid(foundryAccount.id, principalId, foundryProjectManagerRoleName)
  scope: foundryAccount
  properties: {
    roleDefinitionId: roleDefinitions(foundryProjectManagerRoleName).id
    principalId: principalId
    principalType: principalType
  }
}

// Presenter -> Application Insights: Monitoring Reader (read traces).
resource presenterMonitoringReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (hasPresenter && hasAppInsights) {
  name: guid(applicationInsightsResourceId, principalId, monitoringReaderRoleName)
  scope: appInsights
  properties: {
    roleDefinitionId: roleDefinitions(monitoringReaderRoleName).id
    principalId: principalId
    principalType: principalType
  }
}

// The project's principal ID is only known at deployment time, so the assignment names below use
// the project resource ID in its place.

// Foundry project identity -> Foundry account: Foundry User (Agent Insights reads Hosted Agent metadata).
resource projectFoundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundryAccount.id, foundryAccount::project.id, foundryUserRoleName)
  scope: foundryAccount
  properties: {
    roleDefinitionId: roleDefinitions(foundryUserRoleName).id
    principalId: foundryAccount::project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// Foundry project identity -> Application Insights: Monitoring Reader (Agent Insights reads traces).
resource projectMonitoringReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (hasAppInsights) {
  name: guid(applicationInsightsResourceId, foundryAccount::project.id, monitoringReaderRoleName)
  scope: appInsights
  properties: {
    roleDefinitionId: roleDefinitions(monitoringReaderRoleName).id
    principalId: foundryAccount::project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// Foundry account identity -> Application Insights: Monitoring Reader (kept from the known-good
// deployment, where Agent Insights read monitoring evidence with the account identity too).
resource accountMonitoringReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (hasAppInsights) {
  name: guid(applicationInsightsResourceId, foundryAccount.id, monitoringReaderRoleName)
  scope: appInsights
  properties: {
    roleDefinitionId: roleDefinitions(monitoringReaderRoleName).id
    principalId: foundryAccount.identity.principalId
    principalType: 'ServicePrincipal'
  }
}
