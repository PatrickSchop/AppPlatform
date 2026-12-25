// Deployed via a module with an explicit `scope` from app.bicep, because the SQL
// server lives in the shared resource group while the rest of app.bicep deploys into
// the app's own resource group — a plain resource can't span two scopes in one file.

param sqlServerName string
param appName string
param location string
param sqlSkuName string

@description('Use the Azure SQL free offer (General Purpose serverless, 100,000 vCore seconds and 32 GB a month, auto-pauses until next month once used up). Azure only grants it when the database is created: an existing paid database cannot be switched to it, nor can a copy of one.')
param useFreeOffer bool = false

resource sqlServer 'Microsoft.Sql/servers@2019-06-01-preview' existing = {
  name: sqlServerName
}

// The free offer is serverless only; sqlSkuName is ignored when it is on.
var freeSku = {
  name: 'GP_S_Gen5_1'
  tier: 'GeneralPurpose'
  family: 'Gen5'
  capacity: 1
}

var freeProperties = {
  zoneRedundant: false
  useFreeLimit: true
  freeLimitExhaustionBehavior: 'AutoPause'
  autoPauseDelay: 60
  minCapacity: json('0.5')
  requestedBackupStorageRedundancy: 'Local'
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sqlServer
  name: appName
  location: location
  sku: useFreeOffer ? freeSku : { name: sqlSkuName }
  properties: useFreeOffer ? freeProperties : { zoneRedundant: false }
}

output databaseName string = database.name

output databaseId string = database.id
