// Part of guard.bicep deployed into the site's resource group: the budget and the deleter's role.

targetScope = 'resourceGroup'

param actionGroupId string
param deleterPrincipalId string
param budgetAmount int
param budgetStart string

// Contributor on this group only: enough to delete it, nothing outside it.
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f7382dd24c'

resource deleterCanDelete 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, deleterPrincipalId, contributorRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', contributorRoleId)
    principalId: deleterPrincipalId
    principalType: 'ServicePrincipal'
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: 'juzmowie-guard'
  properties: {
    category: 'Cost'
    amount: budgetAmount
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStart }
    notifications: {
      actualOverBudget: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 100
        thresholdType: 'Actual'
        // The email goes through the action group; the API still requires the list.
        contactEmails: []
        contactGroups: [actionGroupId]
      }
    }
  }
}
