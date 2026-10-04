// One deployment per data region. Pass canadacentral or australiaeast.
// This file is not deployed by CI.

@description('Azure region for this deployment.')
param location string = 'canadacentral'

@description('Short name used on every resource. Letters and numbers only.')
param namePrefix string = 'wicket'

@description('Object id of the Entra admin for Azure SQL. The web app has no SQL password.')
param sqlAdminObjectId string

@description('Display name of the Entra SQL admin.')
param sqlAdminName string

@description('App Service SKU. Raise this before a real firm is onboarded.')
param appSku string = 'B1'

var suffix = uniqueString(resourceGroup().id, location)
var identityName = '${namePrefix}-id'
var planName = '${namePrefix}-plan'
var appName = '${namePrefix}-app-${suffix}'
var sqlName = '${namePrefix}-sql-${suffix}'
var dbName = 'intake'
var storageName = take('wk${uniqueString(resourceGroup().id, location)}', 24)
var vaultName = take('wk${uniqueString(resourceGroup().id, 'kv')}', 24)
var workspaceName = '${namePrefix}-logs'
var insightsName = '${namePrefix}-insights'

resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: identityName
  location: location
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: planName
  location: location
  sku: {
    name: appSku
  }
  kind: 'linux'
  properties: {
    reserved: true
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: workspaceName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource insights 'Microsoft.Insights/components@2020-02-02' = {
  name: insightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  sku: {
    name: 'Standard_LRS'
  }
  kind: 'StorageV2'
  properties: {
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
    supportsHttpsTrafficOnly: true
    publicNetworkAccess: 'Enabled'
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
}

resource intakeContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobService
  name: 'intake'
  properties: {
    publicAccess: 'None'
  }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    publicNetworkAccess: 'Enabled'
    sku: {
      name: 'standard'
      family: 'A'
    }
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: sqlName
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'User'
      login: sqlAdminName
      sid: sqlAdminObjectId
      tenantId: subscription().tenantId
      azureADOnlyAuthentication: true
    }
  }
}

resource sqlDb 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sql
  name: dbName
  location: location
  sku: {
    name: 'Basic'
    tier: 'Basic'
  }
  properties: {
    collation: 'SQL_Latin1_General_CP1_CI_AS'
  }
}

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${appIdentity.id}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|8.0'
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      appSettings: [
        {
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: insights.properties.ConnectionString
        }
        {
          name: 'AZURE_CLIENT_ID'
          value: appIdentity.properties.clientId
        }
        {
          name: 'ConnectionStrings__Regional'
          value: 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Database=${dbName};Authentication=Active Directory Default;Encrypt=True'
        }
        {
          name: 'Ai__Provider'
          value: 'fake'
        }
        {
          name: 'Demo__ShowMfaCode'
          value: 'false'
        }
        {
          name: 'Blob__AccountUrl'
          value: 'https://${storage.name}.blob.${environment().suffixes.storage}'
        }
        {
          name: 'Blob__Container'
          value: 'intake'
        }
      ]
    }
  }
}

var blobRole = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var secretsRole = '4633458b-17de-408a-b874-0445c86b69e6'

resource blobGrant 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, appIdentity.id, blobRole)
  scope: storage
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobRole)
    principalId: appIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

resource vaultGrant 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, appIdentity.id, secretsRole)
  scope: vault
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsRole)
    principalId: appIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

output appName string = app.name
output sqlServer string = sql.properties.fullyQualifiedDomainName
output keyVault string = vault.name
output storageAccount string = storage.name
output identityClientId string = appIdentity.properties.clientId
