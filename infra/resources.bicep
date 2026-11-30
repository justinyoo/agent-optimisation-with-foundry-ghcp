// Resource-group-scoped resources (azd convention). main.bicep calls this file with `scope: rg`.
//
// 1) Foundry: the module calls, variables, and outputs marked "ejected" are moved verbatim from
//    the ejected main.bicep; only their `scope: resourceGroup` lines were removed because this
//    file already runs in the resource group. The ejected files under modules/ are unchanged.
// 2) App: presenter and project identity roles, the Container Apps environment, and the web
//    Container App with its roles.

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

@description('The location used for all deployed resources')
param location string = resourceGroup().location

@description('Tags that will be applied to all resources')
param tags object = {}

@description('Id of the user or app to assign application roles')
param principalId string

@description('Principal type of user or app')
param principalType string

// Foundry parameters (ejected; same names, types, and defaults)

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
@description('Model deployment of the baseline agent configuration. The web app reports it as CONTOSO_MODEL_DEPLOYMENT.')
param modelDeploymentName string

@description('Agent configuration the web app reports as CONTOSO_CONFIGURATION.')
param contosoConfiguration string = 'baseline'

@description('Instruction hash the web app reports as CONTOSO_INSTRUCTION_SHA. Empty leaves the variable unset.')
param contosoInstructionSha string = ''

@description('Whether the web Container App already exists. azd sets SERVICE_WEB_RESOURCE_EXISTS before every provision.')
param webExists bool = false

var abbrs = loadJsonContent('./abbreviations.json')
// Same token as the ejected modules/resources.bicep (cog-<token>, cr<token>), so app resource
// names share the Foundry suffix. Without a salt it is azd's usual
// uniqueString(subscription().id, resourceGroup().id, location).
var resourceToken = empty(resourceTokenSalt)
  ? uniqueString(subscription().id, resourceGroup().id, location)
  : uniqueString(subscription().id, resourceGroup().id, location, resourceTokenSalt)

// Ejected variables

// Private monitoring needs a verified network. Managed egress reaches the private scope through a managed-network outbound rule.
var privateMonitoringBlocked = enableNetworkIsolation && !monitoringPrivateLinkApproved && (monitoringMode == 'create' || monitoringMode == 'reuse-connect')
var effectiveMonitoringMode = privateMonitoringBlocked ? 'none' : monitoringMode
var managedMonitoringRule = enableNetworkIsolation && useManagedEgress && (effectiveMonitoringMode == 'create' || effectiveMonitoringMode == 'reuse-connect')
// The outbound rule needs the managed network resource, so an unset mode defaults to AllowInternetOutbound.
var effectiveManagedIsolationMode = managedMonitoringRule && empty(managedIsolationMode) ? 'AllowInternetOutbound' : managedIsolationMode

// 1) Foundry (ejected module calls)

module resources 'modules/resources.bicep' = {
  name: 'foundry-resources'
  params: {
    location: location
    tags: tags
    resourceTokenSalt: resourceTokenSalt
    foundryProjectName: foundryProjectName
    deployments: deployments
    includeAcr: includeAcr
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
    managedIsolationMode: effectiveManagedIsolationMode
    dnsZonesResourceGroup: dnsZonesResourceGroup
    dnsZonesSubscription: dnsZonesSubscription
  }
}

module monitoring 'modules/monitoring.bicep' = if (effectiveMonitoringMode != 'none') {
  name: 'foundry-monitoring'
  params: {
    mode: effectiveMonitoringMode
    location: location
    tags: tags
    projectResourceId: resources.outputs.AZURE_AI_PROJECT_ID
    applicationInsightsResourceId: applicationInsightsResourceId
    createConnection: monitoringCreateConnection
    existingConnectionName: monitoringConnectionName
    environmentName: contains(tags, 'azd-env-name') ? string(tags['azd-env-name']) : ''
    resourceTokenSalt: resourceTokenSalt
    privateNetwork: enableNetworkIsolation
    vnetId: resources.outputs.NETWORK_VNET_ID
    vnetLocation: resources.outputs.NETWORK_VNET_LOCATION
    peSubnetId: resources.outputs.NETWORK_PE_SUBNET_ID
    managedEgressRule: managedMonitoringRule
    dnsZonesResourceGroup: dnsZonesResourceGroup
    dnsZonesSubscription: dnsZonesSubscription
  }
}

// 2) App

// Presenter and Foundry project identity roles. Role names are resolved with roleDefinitions().
module platformRoles 'modules/platform-roles.bicep' = {
  name: 'platform-roles'
  params: {
    principalId: principalId
    principalType: principalType
    foundryAccountName: resources.outputs.AZURE_AI_ACCOUNT_NAME
    foundryProjectName: resources.outputs.AZURE_AI_PROJECT_NAME
    applicationInsightsResourceId: effectiveMonitoringMode != 'none' ? monitoring!.outputs.applicationInsightsResourceId : ''
  }
}

// Web portal: Container Apps environment and the `web` Container App with a system-assigned
// identity. It needs the ejected monitoring resources in this resource group (monitoringMode
// 'create') and the ejected registry (includeAcr).

var applicationInsightsName = last(split(monitoring!.outputs.applicationInsightsResourceId, '/'))
var registryName = last(split(resources.outputs.AZURE_CONTAINER_REGISTRY_RESOURCE_ID, '/'))

// The azure.yaml service name is also the Container App name; azd finds the app by its
// azd-service-name tag.
var webName = 'web'
var webTags = union(tags, { 'azd-service-name': webName })
// Public image that listens on 8080 like the real portal, so the ingress target port never changes.
var webPlaceholderImage = 'mcr.microsoft.com/dotnet/samples:aspnetapp'
var webTargetPort = 8080
var webContainerResources = {
  cpu: json('0.5')
  memory: '1.0Gi'
}
var webScaleSettings = {
  minReplicas: 1
  maxReplicas: 1
}
// HTTP probes on the dependency-free /healthz endpoint, which both the placeholder image and the
// portal serve. Never probe /api/health: it calls Foundry. Limits: failureThreshold 1-10,
// initialDelaySeconds 1-60, successThreshold 1 for startup and liveness.
var webProbes = [
  {
    type: 'Startup'
    httpGet: {
      path: '/healthz'
      port: webTargetPort
      scheme: 'HTTP'
    }
    initialDelaySeconds: 1
    periodSeconds: 10
    timeoutSeconds: 3
    failureThreshold: 10
  }
  {
    type: 'Readiness'
    httpGet: {
      path: '/healthz'
      port: webTargetPort
      scheme: 'HTTP'
    }
    initialDelaySeconds: 1
    periodSeconds: 10
    timeoutSeconds: 3
    failureThreshold: 3
    successThreshold: 1
  }
  {
    type: 'Liveness'
    httpGet: {
      path: '/healthz'
      port: webTargetPort
      scheme: 'HTTP'
    }
    initialDelaySeconds: 10
    periodSeconds: 30
    timeoutSeconds: 5
    failureThreshold: 3
  }
]
var webAppInsightsSecretName = 'appinsights-connection-string'

// Portal settings. The connection string is a Container App secret: the AVM module declares
// secrets[].value @secure(), so deployment history doesn't keep it and the env entry only
// references it.
var webEnv = concat(
  [
    {
      name: 'FOUNDRY_PROJECT_ENDPOINT'
      value: resources.outputs.FOUNDRY_PROJECT_ENDPOINT
    }
    {
      name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
      secretRef: webAppInsightsSecretName
    }
    {
      // DefaultAzureCredential then uses only the system-assigned identity.
      name: 'AZURE_TOKEN_CREDENTIALS'
      value: 'ManagedIdentityCredential'
    }
    {
      name: 'CONTOSO_AGENT_NAME'
      value: 'contoso-travel'
    }
    {
      name: 'CONTOSO_CONFIGURATION'
      value: contosoConfiguration
    }
    {
      name: 'CONTOSO_MODEL_DEPLOYMENT'
      value: modelDeploymentName
    }
    {
      // Paths inside the portal image.
      name: 'CONTOSO_FIXTURES_DIR'
      value: '/app/fixtures'
    }
    {
      name: 'CONTOSO_PORTAL_PROMPTS_FILE'
      value: '/app/portal-prompts.json'
    }
  ],
  empty(contosoInstructionSha)
    ? []
    : [
        {
          name: 'CONTOSO_INSTRUCTION_SHA'
          value: contosoInstructionSha
        }
      ]
)

module containerAppsEnvironment 'br/public:avm/res/app/managed-environment:0.17.1' = {
  name: 'container-apps-environment'
  params: {
    name: '${abbrs.appManagedEnvironments}${resourceToken}'
    location: location
    tags: tags
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsWorkspaceResourceId: monitoring!.outputs.logAnalyticsWorkspaceResourceId
    }
    // 0.17 defaults: publicNetworkAccess 'Disabled' and zoneRedundant true (needs a VNet).
    publicNetworkAccess: 'Enabled'
    zoneRedundant: false
    // Workload profiles (v2) environment; Consumption-only (v1) is the legacy type.
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

module webFetchLatestImage 'modules/fetch-container-image.bicep' = {
  name: 'web-fetch-image'
  params: {
    exists: webExists
    name: webName
  }
}

module webLookups 'modules/web-lookups.bicep' = {
  name: 'web-lookups'
  params: {
    applicationInsightsName: applicationInsightsName
    registryName: registryName
  }
}

// System-assigned identity bootstrap. A Container App whose registries[] uses identity 'system'
// cannot be created before that identity has the pull role: Container Apps builds the registry
// credential at creation (even for a public image) and stays InProgress ("Failed to construct
// registry secret ... ACR token exchange endpoint returned error status: 401") until the
// operation expires. So on the first provision the app is created without registries, the roles
// are assigned, and the `web` module below adds the registry. Later provisions (webExists) skip
// the bootstrap.
module webBootstrap 'br/public:avm/res/app/container-app:0.23.1' = if (!webExists) {
  name: 'web-bootstrap'
  params: {
    name: webName
    location: location
    tags: webTags
    environmentResourceId: containerAppsEnvironment.outputs.resourceId
    workloadProfileName: 'Consumption'
    managedIdentities: {
      systemAssigned: true
    }
    ingressExternal: true
    ingressTargetPort: webTargetPort
    ingressAllowInsecure: false
    scaleSettings: webScaleSettings
    containers: [
      {
        name: webName
        image: webPlaceholderImage
        resources: webContainerResources
        probes: webProbes
      }
    ]
  }
}

resource webExisting 'Microsoft.App/containerApps@2026-01-01' existing = if (webExists) {
  name: webName
}

// Web identity roles. The principal ID is passed as a module parameter so the assignment names
// can include it.
module webRoles 'modules/web-roles.bicep' = {
  name: 'web-roles'
  params: {
    principalId: webExists ? webExisting!.identity.principalId : webBootstrap!.outputs.systemAssignedMIPrincipalId!
    foundryAccountName: resources.outputs.AZURE_AI_ACCOUNT_NAME
    foundryProjectName: resources.outputs.AZURE_AI_PROJECT_NAME
    registryName: registryName
    registryPullRoleName: webLookups.outputs.registryPullRoleName
    applicationInsightsName: applicationInsightsName
  }
}

module web 'br/public:avm/res/app/container-app:0.23.1' = {
  name: 'web'
  dependsOn: [
    webRoles
  ]
  params: {
    name: webName
    location: location
    tags: webTags
    environmentResourceId: containerAppsEnvironment.outputs.resourceId
    workloadProfileName: 'Consumption'
    managedIdentities: {
      systemAssigned: true
    }
    // Needs the pull role (web-roles above). Right after a new assignment, Container Apps
    // retries the registry credential until the role has propagated.
    registries: [
      {
        server: resources.outputs.AZURE_CONTAINER_REGISTRY_ENDPOINT
        identity: 'system'
      }
    ]
    secrets: [
      {
        name: webAppInsightsSecretName
        value: webLookups.outputs.applicationInsightsConnectionString
      }
    ]
    activeRevisionsMode: 'Single'
    ingressExternal: true
    ingressTargetPort: webTargetPort
    ingressAllowInsecure: false
    // Blazor Server keeps a circuit per browser session on one replica.
    stickySessionsAffinity: 'sticky'
    scaleSettings: webScaleSettings
    containers: [
      {
        name: webName
        // azd deploy web replaces the image; re-provisioning keeps it (fetch-container-image).
        image: webFetchLatestImage.outputs.?containers[?0].?image ?? webPlaceholderImage
        resources: webContainerResources
        env: webEnv
        probes: webProbes
      }
    ]
  }
}

// Outputs (ejected names; main.bicep re-exports them)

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
output AZURE_APPLICATION_INSIGHTS_RESOURCE_ID string = effectiveMonitoringMode != 'none' ? monitoring!.outputs.applicationInsightsResourceId : ''
output AZURE_APPLICATION_INSIGHTS_APP_ID string = effectiveMonitoringMode != 'none' ? monitoring!.outputs.applicationInsightsAppId : ''
output AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID string = effectiveMonitoringMode != 'none' ? monitoring!.outputs.logAnalyticsWorkspaceResourceId : ''
output AZURE_AI_PROJECT_APPINSIGHTS_CONNECTION_NAME string = effectiveMonitoringMode != 'none' ? monitoring!.outputs.projectConnectionName : ''
output AZD_FOUNDRY_MONITORING_MODE string = effectiveMonitoringMode
output AZD_MONITORING_PRIVATE_LINK_SCOPE_ID string = effectiveMonitoringMode != 'none' ? monitoring!.outputs.privateLinkScopeResourceId : ''

// App outputs

output AZURE_CONTAINER_APPS_ENVIRONMENT_ID string = containerAppsEnvironment.outputs.resourceId
output AZURE_CONTAINER_APPS_ENVIRONMENT_NAME string = containerAppsEnvironment.outputs.name
output AZURE_RESOURCE_WEB_ID string = web.outputs.resourceId
output SERVICE_WEB_NAME string = web.outputs.name
output WEB_URL string = 'https://${web.outputs.fqdn}'
