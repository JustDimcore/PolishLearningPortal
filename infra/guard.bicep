// A money guard for the site: when the site's resource group costs more than the budget in a month, an email is
// sent and a Logic App deletes the whole group, so nothing is billed after the free grants end (or are exceeded).
// Lives in its own resource group, so it does not delete itself. Deploy and remove: see infra/README.md.

targetScope = 'resourceGroup'

@description('Region of the Logic App.')
param location string = resourceGroup().location

@description('The resource group of the site, deleted when its budget is exceeded.')
param siteResourceGroup string = 'juzmowie'

@description('Monthly budget of the site in the billing currency; above it the site is deleted.')
param budgetAmount int = 1

@description('Where to send the "budget exceeded" email. Passed at deploy time, never stored in the repository.')
param alertEmail string

@description('First day of the budget; a budget starts on the first of a month.')
param budgetStart string = utcNow('yyyy-MM-01')

// Deletes the site's resource group through the ARM API, signed in as its own managed identity.
resource deleteSite 'Microsoft.Logic/workflows@2019-05-01' = {
  name: 'juzmowie-delete-site'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    state: 'Enabled'
    definition: {
      '$schema': 'https://schema.management.azure.com/providers/Microsoft.Logic/schemas/2016-06-01/workflowdefinition.json#'
      contentVersion: '1.0.0.0'
      triggers: {
        manual: {
          type: 'Request'
          kind: 'Http'
        }
      }
      actions: {
        deleteResourceGroup: {
          type: 'Http'
          inputs: {
            method: 'DELETE'
            uri: '${environment().resourceManager}subscriptions/${subscription().subscriptionId}/resourceGroups/${siteResourceGroup}?api-version=2021-04-01'
            authentication: {
              type: 'ManagedServiceIdentity'
              audience: environment().resourceManager
            }
          }
        }
      }
    }
  }
}

resource alerts 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'juzmowie-guard'
  location: 'global'
  properties: {
    groupShortName: 'juzguard'
    enabled: true
    emailReceivers: [
      {
        name: 'owner'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
    logicAppReceivers: [
      {
        name: 'delete-site'
        resourceId: deleteSite.id
        callbackUrl: listCallbackUrl('${deleteSite.id}/triggers/manual', '2019-05-01').value
        useCommonAlertSchema: true
      }
    ]
  }
}

// The budget and the right to delete live on the site's group.
module site 'guard-site.bicep' = {
  name: 'guard-site'
  scope: resourceGroup(siteResourceGroup)
  params: {
    actionGroupId: alerts.id
    deleterPrincipalId: deleteSite.identity.principalId
    budgetAmount: budgetAmount
    budgetStart: budgetStart
  }
}
