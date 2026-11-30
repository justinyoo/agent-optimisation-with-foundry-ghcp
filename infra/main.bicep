// Entry point (azd convention): subscription scope. Creates the resource group, then calls
// resources.bicep (resource group scope), which calls modules/* and Azure Verified Modules.
//
// The Foundry part was ejected with `azd ai project add --infra=bicep` (azd 1.40.0,
// azure.ai.projects 1.1.1, azure.ai.agents 1.2.0). The ejected main.bicep parameters are kept
// here with the same names, types, and defaults, except `resourceGroupName` and `tags`, which
// follow the azd convention below. See README.md for the eject record.

targetScope = 'subscription'

// User-defined types (copied from the ejected main.bicep)

@description('Shape of one model deployment entry in azure.yaml.')
type deploymentsType = deploymentType[]

@description('Shape of a single model deployment.')
type deploymentType = {
  name: string
  model: {
    name: string
    format: string
    version: string
  }
  sku: {
    name: string
    capacity: int
  }
}

// Standard azd parameters

@minLength(1)
@maxLength(64)
@description('Name of the environment that can be used as part of naming resource convention')
param environmentName string

@minLength(1)
@description('Primary location for all resources')
param location string

@description('Id of the user or app to assign application roles')
param principalId string = ''

@description('Principal type of user or app')
param principalType string = 'User'

// Foundry parameters (ejected; passed to resources.bicep unchanged)

@description('Optional salt to vary resource names across re-provisions.')
param resourceTokenSalt string = ''

@description('Foundry project name. 3-32 alphanumeric/hyphen chars.')
@minLength(3)
@maxLength(32)
param foundryProjectName string

@description('Model deployments to provision on the Foundry account.')
param deployments deploymentsType = []

@description('Include an Azure Container Registry. Set true when any agent uses docker:.')
param includeAcr bool = false

@description('Monitoring graph. None skips setup without deleting existing resources.')
@allowed([
  'none'
  'create'
  'reuse-connect'
  'already-connected'
])
param monitoringMode string = 'create'
param applicationInsightsResourceId string = ''
param monitoringCreateConnection bool = true
param monitoringConnectionName string = ''

@description('Full ARM ID of an existing container registry to reuse instead of creating one.')
param existingAcrResourceId string = ''

@description('The selected pull identity already has a matching registry pull role assignment.')
param acrPullAssigned bool = false

@description('Unique access operation ID persisted by azd before deployment.')
param acrAccessOperationId string = ''

@description('Registry pull role persisted with the access operation.')
param acrPullRoleDefinitionId string = ''

@description('Owned registry grants retained for recovery after local state loss.')
#disable-next-line no-unused-params
param acrOwnedAssignments array = []

@description('Master switch: when true the account is VNet-bound (private).')
param enableNetworkIsolation bool = false

@description('When true (and isolation on), the agent runtime uses the Microsoft-managed network instead of injecting into a customer subnet.')
param useManagedEgress bool = false

@description('ARM id of the existing customer VNet (byo mode).')
param vnetId string = ''

@description('Agent (delegated) subnet name.')
param agentSubnetName string = 'agent-subnet'

@description('Agent subnet CIDR. Empty derives a /24 from the VNet space.')
param agentSubnetPrefix string = ''

@description('When true, create the agent subnet; when false, reference it.')
param createAgentSubnet bool = false

@description('Private-endpoint subnet name.')
param peSubnetName string = 'pe-subnet'

@description('Private-endpoint subnet CIDR. Empty derives a /24 from the VNet space.')
param peSubnetPrefix string = ''

@description('When true, create the PE subnet; when false, reference it.')
param createPESubnet bool = false

@description('Managed-network isolation mode (managed mode).')
param managedIsolationMode string = ''

@description('Resource group holding existing private DNS zones. Empty creates new zones.')
param dnsZonesResourceGroup string = ''

@description('Subscription holding existing private DNS zones. Empty defaults to this subscription.')
param dnsZonesSubscription string = ''

@description('Set by azd after it verified the VNet has no conflicting Azure Monitor private endpoint. A network-isolated deployment without it never creates the private monitoring path.')
param monitoringPrivateLinkApproved bool = false

// App parameters

@minLength(1)
@description('Model deployment of the baseline agent configuration; must be one of `deployments`. Output as AZURE_AI_MODEL_DEPLOYMENT_NAME.')
param modelDeploymentName string

@description('Agent configuration the web app reports as CONTOSO_CONFIGURATION.')
param contosoConfiguration string = 'baseline'

@description('Instruction hash the web app reports as CONTOSO_INSTRUCTION_SHA. Empty leaves the variable unset.')
param contosoInstructionSha string = ''

@description('Whether the web Container App already exists. azd sets SERVICE_WEB_RESOURCE_EXISTS before every provision.')
param webExists bool = false

// Tags that should be applied to all resources.
var tags = {
  'azd-env-name': environmentName
  product: 'Contoso Travel Concierge'
}

// Organize resources in a resource group
resource rg 'Microsoft.Resources/resourceGroups@2021-04-01' = {
  name: 'rg-${environmentName}'
  location: location
  tags: tags
}

module resources 'resources.bicep' = {
  scope: rg
  name: 'resources'
  params: {
    location: location
    tags: tags
    principalId: principalId
    principalType: principalType
    resourceTokenSalt: resourceTokenSalt
    foundryProjectName: foundryProjectName
    deployments: deployments
    includeAcr: includeAcr
    monitoringMode: monitoringMode
    applicationInsightsResourceId: applicationInsightsResourceId
    monitoringCreateConnection: monitoringCreateConnection
    monitoringConnectionName: monitoringConnectionName
    existingAcrResourceId: existingAcrResourceId
    acrPullAssigned: acrPullAssigned
    acrAccessOperationId: acrAccessOperationId
    acrPullRoleDefinitionId: acrPullRoleDefinitionId
    enableNetworkIsolation: enableNetworkIsolation
    useManagedEgress: useManagedEgress
    vnetId: vnetId
    agentSubnetName: agentSubnetName
    agentSubnetPrefix: agentSubnetPrefix
    createAgentSubnet: createAgentSubnet
    peSubnetName: peSubnetName
    peSubnetPrefix: peSubnetPrefix
    createPESubnet: createPESubnet
    managedIsolationMode: managedIsolationMode
    dnsZonesResourceGroup: dnsZonesResourceGroup
    dnsZonesSubscription: dnsZonesSubscription
    monitoringPrivateLinkApproved: monitoringPrivateLinkApproved
    modelDeploymentName: modelDeploymentName
    contosoConfiguration: contosoConfiguration
    contosoInstructionSha: contosoInstructionSha
    webExists: webExists
  }
}

// Outputs: same names as the ejected main.bicep (read by azd and the Foundry extensions)

output AZURE_RESOURCE_GROUP string = rg.name
output AZURE_FOUNDRY_RESOURCE_GROUP string = rg.name
output AZURE_AI_PROJECT_ID string = resources.outputs.AZURE_AI_PROJECT_ID
output AZURE_AI_ACCOUNT_NAME string = resources.outputs.AZURE_AI_ACCOUNT_NAME
output AZURE_AI_PROJECT_NAME string = resources.outputs.AZURE_AI_PROJECT_NAME
output AZURE_OPENAI_ENDPOINT string = resources.outputs.AZURE_OPENAI_ENDPOINT
output FOUNDRY_PROJECT_ENDPOINT string = resources.outputs.FOUNDRY_PROJECT_ENDPOINT
output AZURE_CONTAINER_REGISTRY_ENDPOINT string = resources.outputs.AZURE_CONTAINER_REGISTRY_ENDPOINT
output AZURE_CONTAINER_REGISTRY_RESOURCE_ID string = resources.outputs.AZURE_CONTAINER_REGISTRY_RESOURCE_ID
output AZURE_AI_PROJECT_ACR_CONNECTION_NAME string = resources.outputs.AZURE_AI_PROJECT_ACR_CONNECTION_NAME
output AZURE_FOUNDRY_NETWORK_MODE string = resources.outputs.AZURE_FOUNDRY_NETWORK_MODE
output AZURE_FOUNDRY_MANAGED_ISOLATION_MODE string = resources.outputs.AZURE_FOUNDRY_MANAGED_ISOLATION_MODE
output AZURE_APPLICATION_INSIGHTS_RESOURCE_ID string = resources.outputs.AZURE_APPLICATION_INSIGHTS_RESOURCE_ID
output AZURE_APPLICATION_INSIGHTS_APP_ID string = resources.outputs.AZURE_APPLICATION_INSIGHTS_APP_ID
output AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID string = resources.outputs.AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID
output AZURE_AI_PROJECT_APPINSIGHTS_CONNECTION_NAME string = resources.outputs.AZURE_AI_PROJECT_APPINSIGHTS_CONNECTION_NAME
output AZD_FOUNDRY_MONITORING_MODE string = resources.outputs.AZD_FOUNDRY_MONITORING_MODE
output AZD_MONITORING_PRIVATE_LINK_SCOPE_ID string = resources.outputs.AZD_MONITORING_PRIVATE_LINK_SCOPE_ID

// App outputs

output AZURE_AI_MODEL_DEPLOYMENT_NAME string = modelDeploymentName
output AZURE_CONTAINER_APPS_ENVIRONMENT_ID string = resources.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_ID
output AZURE_CONTAINER_APPS_ENVIRONMENT_NAME string = resources.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_NAME
output AZURE_RESOURCE_WEB_ID string = resources.outputs.AZURE_RESOURCE_WEB_ID
output SERVICE_WEB_NAME string = resources.outputs.SERVICE_WEB_NAME
output WEB_URL string = resources.outputs.WEB_URL
