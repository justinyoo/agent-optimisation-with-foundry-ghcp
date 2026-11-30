// App module (azd convention, same as the azd scaffold's modules/fetch-container-image.bicep):
// returns the containers of an existing Container App so re-provisioning keeps the image
// that `azd deploy` set. `exists` comes from SERVICE_<NAME>_RESOURCE_EXISTS, which azd sets
// before every provision.
param exists bool
param name string

resource existingApp 'Microsoft.App/containerApps@2026-01-01' existing = if (exists) {
  name: name
}

output containers array = exists ? existingApp!.properties.template.containers : []
