// Part of main.bicep: makes an identity the Entra administrator of the Postgres server. A module, because the
// administrator's name is the identity's object id, which is known only once the identity exists.

targetScope = 'resourceGroup'

param serverName string
param principalId string
param principalName string

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' existing = {
  name: serverName
}

resource admin 'Microsoft.DBforPostgreSQL/flexibleServers/administrators@2024-08-01' = {
  parent: server
  name: principalId
  properties: {
    principalType: 'ServicePrincipal'
    principalName: principalName
    tenantId: tenant().tenantId
  }
}
