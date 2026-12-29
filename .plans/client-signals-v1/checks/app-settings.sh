#!/usr/bin/env bash
# Gives the verification app of step P10 its sign-in settings and its config directory: two made-up tenants, and the
# az user as editor in both. The real ids go from az straight into the app settings; nothing is printed or saved.
#   bash app-settings.sh
set -u # no -e: a value az does not give is reported below
app=signalscheck-api
group=SignalsCheck
clean() { tr -d '\r\n'; }
audience="$(curl -sS --fail --retry 5 --retry-delay 5 --retry-all-errors https://psmanagement-api.azurewebsites.net/configuration.json \
  | grep -oE 'api://[0-9a-f-]{36}' | head -1)"
oid="$(az ad signed-in-user show --query id -o tsv 2>/dev/null | clean)"
tid="$(az account show --query tenantId -o tsv 2>/dev/null | clean)"
signin="$(az functionapp config appsettings list -g Management -n psmanagement-api \
  --query "[?name=='authentication__azureEntraId__tenantId'].value" -o tsv 2>/dev/null | clean)"
for value in "$audience" "$oid" "$tid" "$signin"; do
  [ -n "$value" ] || { echo "FAILED: a value is missing (audience, object id, tenant id or sign-in tenant)"; exit 1; }
done
one=11111111-1111-1111-1111-111111111111
two=22222222-2222-2222-2222-222222222222
d=tenancy__devDirectory__
# AZURE_FUNCTIONS_ENVIRONMENT: the config directory refuses to run while the host environment is Production, which is
# what Azure uses without this setting. DEV_ENVIRONMENT does not change that.
if az functionapp config appsettings set -g "$group" -n "$app" -o none --settings \
  DEV_ENVIRONMENT=development AZURE_FUNCTIONS_ENVIRONMENT=Staging WEBSITE_RUN_FROM_PACKAGE=1 \
  tenancy__directory=config \
  "authentication__azureEntraId__tenantId=$signin" \
  "authentication__azureEntraId__clientId=${audience#api://}" \
  "authentication__azureEntraId__additionalAudiences__0=$audience" \
  "${d}tenants__0__id=$one" "${d}tenants__0__name=One" "${d}tenants__1__id=$two" "${d}tenants__1__name=Two" \
  "${d}users__0__id=33333333-3333-3333-3333-333333333333" "${d}users__0__displayName=Check" \
  "${d}users__0__oid=$oid" "${d}users__0__tid=$tid" \
  "${d}users__0__memberships__0__tenantId=$one" "${d}users__0__memberships__0__roles__0=editor" \
  "${d}users__0__memberships__1__tenantId=$two" "${d}users__0__memberships__1__roles__0=editor" >/dev/null 2>&1
then echo "settings written"; else echo "FAILED: az could not write the settings"; exit 1; fi
