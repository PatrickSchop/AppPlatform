using '../infra/app.bicep'

param appName = 'TINYAPP-NAME'
param sqlServerName = 'SQL-SERVER-PLACEHOLDER'
param customDomain = ''

// Database. Default: Basic (provisioned, never pauses). For a zero-idle-cost database use the free
// serverless offer (only at creation; it auto-pauses after an hour idle and takes up to a minute to
// resume, during which the web app shows its startup screen). See docs/provisioning.md.
// param sqlSkuName = 'Basic'
// param sqlFreeOffer = true
// param freeOfferAlertEmail = 'you@example.com'
