// The hosted site: one container app (scales to zero) and a Burstable PostgreSQL, both within the Azure free grants.
// No passwords: the app signs in to Postgres with its managed identity, GitHub Actions deploys through OIDC.
// Deploy: see infra/README.md.

targetScope = 'resourceGroup'

@description('Azure region for every resource.')
param location string = resourceGroup().location

@description('Short name used in resource names.')
param name string = 'juzmowie'

@description('Container image; CI later replaces the tag on each deploy.')
param image string = 'ghcr.io/justdimcore/polishlearningportal:latest'

// GitHub signs the OIDC subject with immutable ids: owner@ownerId/name@repoId (gh api repos/<owner>/<name> --jq
// '.owner.id, .id'). A renamed or re-created repository gets other ids, so it cannot reuse the trust.
@description('GitHub repository allowed to deploy through OIDC from its "production" environment, as owner@ownerId/name@repoId.')
param githubRepository string = 'JustDimcore@26014392/PolishLearningPortal@1473688238'

// Sign-in uses OpenID Connect with id_token + form_post: only client ids, which are not secrets. Empty = the provider
// is off and the site shows no sign-in. Registration: infra/README.md.
@description('Client id of the Google OAuth client; empty turns Google sign-in off.')
param googleClientId string = ''

@description('Application (client) id of the Microsoft Entra app registration; empty turns Microsoft sign-in off.')
param microsoftClientId string = ''

@description('Registration and sign-in with a login and a password.')
param passwordSignIn bool = false

var suffix = uniqueString(resourceGroup().id)
var databaseName = 'polish_app'

// Contributor: CI updates the container app, which also needs to join its environment.
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f7382dd24c'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${name}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    // A hard cap: a log storm cannot run up a bill.
    workspaceCapping: { dailyQuotaGb: json('0.15') }
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${name}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

// The app's identity: signs in to Postgres (as its Entra administrator).
resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-app'
  location: location
}

// The identity GitHub Actions deploys as; trusts only the repository's "production" environment.
resource deployIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-deploy'
  location: location
}

resource deployFromGitHub 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: deployIdentity
  name: 'github-production'
  properties: {
    issuer: 'https://token.actions.githubusercontent.com'
    subject: 'repo:${githubRepository}:environment:production'
    audiences: ['api://AzureADTokenExchange']
  }
}

resource deployCanUpdate 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(resourceGroup().id, deployIdentity.id, contributorRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', contributorRoleId)
    principalId: deployIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// Burstable B1ms with 32 GB: what the 12-month free grant covers.
resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: '${name}-pg-${suffix}'
  location: location
  sku: {
    name: 'Standard_B1ms'
    tier: 'Burstable'
  }
  properties: {
    version: '16'
    storage: {
      storageSizeGB: 32
      autoGrow: 'Disabled'
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: { mode: 'Disabled' }
    authConfig: {
      activeDirectoryAuth: 'Enabled'
      passwordAuth: 'Disabled'
      tenantId: tenant().tenantId
    }
    network: { publicNetworkAccess: 'Enabled' }
  }
}

// Reachable from Azure services only (the container app has no fixed outbound IP on the consumption plan);
// sign-in still needs an Entra token of an administrator.
resource allowAzure 'Microsoft.DBforPostgreSQL/flexibleServers/firewallRules@2024-08-01' = {
  parent: postgres
  name: 'AllowAzureServices'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: databaseName
  properties: {
    charset: 'UTF8'
    collation: 'en_US.utf8'
  }
}

module appIsDatabaseAdmin 'postgres-admin.bicep' = {
  name: 'postgres-admin'
  params: {
    serverName: postgres.name
    principalId: appIdentity.properties.principalId
    principalName: appIdentity.name
  }
  dependsOn: [database, allowAzure]
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: name
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${appIdentity.id}': {} }
  }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: image
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          env: [
            // The hosted site never runs Claude: answers without a review wait for the local worker.
            { name: 'Claude__Mode', value: 'Offline' }
            {
              name: 'ConnectionStrings__App'
              value: 'Host=${postgres.properties.fullyQualifiedDomainName};Database=${databaseName};Username=${appIdentity.name};SSL Mode=Require;GSS Encryption Mode=Disable'
            }
            { name: 'Database__EntraAuth', value: 'true' }
            { name: 'AZURE_CLIENT_ID', value: appIdentity.properties.clientId }
            // Ingress routes only this app's host; probes come with the pod address as host.
            { name: 'AllowedHosts', value: '*' }
            // TLS ends at the ingress: trust its X-Forwarded-For/Proto for client addresses and https.
            { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'true' }
            { name: 'Auth__Google__ClientId', value: googleClientId }
            { name: 'Auth__Microsoft__ClientId', value: microsoftClientId }
            { name: 'Auth__Passwords', value: string(passwordSignIn) }
          ]
          probes: [
            {
              type: 'Startup'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 3
              failureThreshold: 20
            }
            {
              type: 'Liveness'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health/ready', port: 8080 }
              periodSeconds: 15
            }
          ]
        }
      ]
      scale: {
        // Zero replicas when idle keeps it within the free grant; the first request after a pause waits for a start.
        minReplicas: 0
        maxReplicas: 1
      }
    }
  }
  dependsOn: [appIsDatabaseAdmin]
}

output url string = 'https://${app.properties.configuration.ingress.fqdn}'
output deployClientId string = deployIdentity.properties.clientId
output tenantId string = tenant().tenantId
output subscriptionId string = subscription().subscriptionId
output containerApp string = app.name
output resourceGroup string = resourceGroup().name
