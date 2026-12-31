#!/usr/bin/env bash
# Instantiates the tinyapp template once per tenancy choice and checks what each variant contains,
# that it builds, and which functions it exposes. Uses a throwaway template hive and a local package
# feed built from this checkout, so it changes nothing on the machine and needs no published packages.
#
#   templates/test-template.sh
set -euo pipefail

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

# dotnet is a native program: give it native paths (git-bash on Windows rewrites them otherwise).
native() { if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else echo "$1"; fi; }

fail() { echo "FAIL: $*" >&2; exit 1; }
has()  { grep -q -- "$2" "$1" || fail "$1 should contain '$2'"; }
lacks(){ if grep -q -- "$2" "$1"; then fail "$1 should not contain '$2'"; fi; }
exists(){ [ -e "$1" ] || fail "missing $1"; }
absent(){ [ ! -e "$1" ] || fail "unexpected $1"; }

version="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$repo/Directory.Build.props" | head -1)"
# Explicit, so it does not depend on the CI/local suffix rules. New for every run: NuGet restores a version it has
# seen before from its cache, and the test would then not see this checkout.
platform="$version-templatetest.$(date +%s)"
trap 'rm -rf "$work" "${NUGET_PACKAGES:-$HOME/.nuget/packages}"/ps.appplatform{,.functions}/"$platform"' EXIT
echo "Packing PS.AppPlatform $platform into a local feed"
dotnet pack "$repo/src/PS.AppPlatform/PS.AppPlatform.csproj" -c Release -p:Version="$platform" -o "$work/feed" >/dev/null
dotnet pack "$repo/src/PS.AppPlatform.Functions/PS.AppPlatform.Functions.csproj" -c Release -p:Version="$platform" -o "$work/feed" >/dev/null

hive="$(native "$work/hive")"
# Install the package, not the folder: packing can drop files that the folder has.
dotnet pack "$repo/templates/PS.AppPlatform.Templates.csproj" -c Release -p:Version="$platform" -o "$work/templates" >/dev/null
package="$work/templates/PS.AppPlatform.Templates.$platform.nupkg"
git -C "$repo" ls-files templates/content/tinyapp | sed 's:^templates/content/tinyapp/::' | LC_ALL=C sort >"$work/expected.txt"
unzip -Z1 "$package" | tr -d '\r' | sed -n 's:^content/\(content/\)\{0,1\}tinyapp/::p' | LC_ALL=C sort >"$work/packed.txt"
diff "$work/expected.txt" "$work/packed.txt" || fail "the template package does not hold exactly the tracked files (< missing, > extra)"
dotnet new install "$(native "$package")" --debug:custom-hive "$hive" >/dev/null

for tenancy in none single multi; do
  echo "=== --tenancy $tenancy"
  app="$work/$tenancy"
  dotnet new tinyapp -n "TT$tenancy" -o "$(native "$app")" --tenancy "$tenancy" \
    --azure-app-name "tt$tenancy" --platform-version "$platform" --skipRestore true \
    --debug:custom-hive "$hive" >/dev/null

  # Never any template syntax left behind.
  if grep -rIlE '^\s*(//|#)\s*#?(if|else|endif)\b.*(TenancyEnabled)|<!--#|TENANCY-MODE-PLACEHOLDER|MANAGEMENT-(URL|AUDIENCE)-PLACEHOLDER' "$app" >/dev/null; then
    fail "template markers were left in the generated app"
  fi

  # Signals are off in a generated app: a registered topic would stop the host. The README says how to turn them on.
  lacks "$app/AppServiceBuilder.cs" AddSignalTopic
  lacks "$app/appsettings.json" '"signals"'
  lacks "$app/appsettings.development.json" '"signals"'
  has "$app/README.md" "signalsEnabled=true"
  exists "$app/.gitignore"
  if [ "$tenancy" = multi ]; then
    # The topic in the README must compile as it stands.
    awk '/^## Signals/{s=1} s&&/```csharp/{c=1;next} c&&/```/{exit} c' "$app/README.md" >"$app/Api/Topics.cs"
    has "$app/Api/Topics.cs" "SignalTopic Items"
  fi

  csproj="$app/TT$tenancy.csproj"
  if [ "$tenancy" = none ]; then
    absent "$app/Manifest.cs"; absent "$app/Data/Item.cs"; absent "$app/Api"; absent "$app/Database/Scripts/110_CreateItems.sql"
    lacks "$csproj" PlatformTenancy
    lacks "$app/Program.cs" AddPlatformTenancy
    lacks "$app/appsettings.json" tenancy
    lacks "$app/appsettings.development.json" tenancy
    lacks "$app/.github/workflows/deploy.yaml" register
    lacks "$app/Data/AppDbContext.cs" "DbSet<Item>"
    lacks "$app/README.md" "## Tenancy"
    lacks "$app/docs/deployment.md" "registering with the management app"
  else
    mode="Single"; [ "$tenancy" = multi ] && mode="Multi"
    exists "$app/Manifest.cs"; exists "$app/Data/Item.cs"; exists "$app/Api/ItemsEndpoints.cs"
    exists "$app/Api/ItemsFunctions.cs"; exists "$app/Database/Scripts/110_CreateItems.sql"
    has "$csproj" "<PlatformTenancy>true</PlatformTenancy>"
    has "$app/Program.cs" AddPlatformTenancy
    has "$app/Manifest.cs" "TenancyMode.$mode"
    has "$app/Manifest.cs" "\"tt$tenancy\""
    has "$app/appsettings.json" "\"mode\": \"$mode\""
    has "$app/appsettings.development.json" "devDirectory"
    has "$app/.github/workflows/deploy.yaml" "register: true"
    has "$app/Data/AppDbContext.cs" "DbSet<Item>"
    has "$app/README.md" "tenancy $mode"
    has "$app/docs/deployment.md" "registering with the management app"
  fi

  # Valid JSON, whatever the conditionals did.
  for json in appsettings.json appsettings.development.json; do
    python3 -c "import json,sys; json.load(open(sys.argv[1], encoding='utf-8-sig'))" "$app/$json" 2>/dev/null \
      || python -c "import json,sys; json.load(open(sys.argv[1], encoding='utf-8-sig'))" "$app/$json" \
      || fail "$json is not valid JSON"
  done

  # Restore from the local feed (platform packages) and nuget.org (everything else).
  cat > "$app/nuget.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$(native "$work/feed")" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="PS.AppPlatform*" /></packageSource>
    <packageSource key="nuget"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF

  dotnet build "$(native "$app")" -c Release >"$work/build-$tenancy.log" 2>&1 \
    || { tail -30 "$work/build-$tenancy.log"; fail "generated app ($tenancy) does not build"; }

  metadata="$(find "$app/bin" -name functions.metadata | head -1)"
  [ -n "$metadata" ] || fail "no functions.metadata for $tenancy"
  has "$metadata" GetSignals
  has "$metadata" GetAnonymousSignals
  lacks "$metadata" ScheduledTaskCheck
  if [ "$tenancy" = none ]; then
    lacks "$metadata" GetMyTenants
    lacks "$metadata" GetItems
  else
    has "$metadata" GetMyTenants
    has "$metadata" GetItems
    has "$metadata" CreateItem
  fi
  echo "ok"
done

echo "=== --frontend angular"
app="$work/angular"
dotnet new tinyapp -n "TTangular" -o "$(native "$app")" --frontend angular --azure-app-name ttangular   --platform-version "$platform" --skipRestore true --debug:custom-hive "$hive" >/dev/null
exists "$app/WebApp/package.json"
for file in .npmrc .gitignore .editorconfig .prettierrc; do exists "$app/WebApp/$file"; done
has "$app/WebApp/.npmrc" "@patrickschop:registry=https://npm.pkg.github.com"
exists "$app/WebApp/src/app/app.config.ts"; exists "$app/WebApp/public/configuration.json"
has "$app/WebApp/public/configuration.json" "TTangular"
if grep -rq onServerSignal "$app/WebApp/src"; then fail "the generated WebApp subscribes to a signal, but signals are off"; fi
has "$app/WebApp/package.json" "\"@patrickschop/app-client-angular\": \"^"
lacks "$app/WebApp/package.json" "file:"
lacks "$app/WebApp/package.json" signalr
absent "$work/none/WebApp"
has "$app/.github/workflows/deploy.yaml" "frontend_path: WebApp"
has "$app/.github/workflows/deploy.yaml" "deploy_frontend: true"
lacks "$work/none/.github/workflows/deploy.yaml" "frontend_path"

# Build the generated web app against the client libraries of this checkout, packed as tarballs,
# the same way the NuGet packages come from a local feed.
if command -v npm >/dev/null 2>&1; then
  mkdir -p "$work/npm"
  for pkg in app-client app-client-angular; do
    if [ "$pkg" = app-client-angular ]; then dir="$repo/clients/$pkg/dist"; else dir="$repo/clients/$pkg"; fi
    [ -d "$dir" ] || fail "build the client libraries first (missing $dir)"
    (cd "$dir" && npm pack --pack-destination "$work/npm" >/dev/null) || fail "npm pack $pkg failed"
  done
  core_tgz="$(ls "$work"/npm/patrickschop-app-client-[0-9]*.tgz | head -1)"
  ng_tgz="$(ls "$work"/npm/patrickschop-app-client-angular-*.tgz | head -1)"
  # Checked above. Removed here because this build uses tarballs and needs no registry sign-in.
  (cd "$app/WebApp" \
    && rm -f .npmrc \
    && npm pkg set "dependencies.@patrickschop/app-client=file:$(native "$core_tgz")" "dependencies.@patrickschop/app-client-angular=file:$(native "$ng_tgz")" \
    && npm install --no-audit --no-fund >"$work/npm-install.log" 2>&1 \
    && npm run build >"$work/npm-build.log" 2>&1) \
    || { tail -30 "$work/npm-install.log" "$work/npm-build.log" 2>/dev/null; fail "generated WebApp does not build"; }
  exists "$app/WebApp/dist/WebApp/browser/index.html"
else
  echo "npm not found: skipping the WebApp build"
fi

echo "ok"

echo "All tenancy variants and the Angular front-end are as expected."
