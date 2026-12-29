# Step P01b: the platform on .NET 10

**Depends on:** P01.
**Container plan:** D9.
**Approval needed:** no. Nothing is deployed or published; the branch is not `main`.

## Goal

Everything the platform builds targets `net10.0`, and the packages that follow the .NET version are on their latest
10.0 patch: Entity Framework Core, the ASP.NET Core authentication, `Microsoft.Extensions.Hosting`. No package of
.NET 9 (end-of-life since 10 November 2026) is left. Behaviour stays the same.

Verified while planning, in a scratch copy: these changes are all that is needed. Other packages stay as they are.

- **Entity Framework Core 10 lets an entity have several named query filters**, and makes `GetQueryFilter()`
  obsolete, which is an error here. The tenant filter is security code, so task 3 handles both kinds of filter.
- **More packages are checked for vulnerabilities on .NET 10**, and warnings are errors here. That is why
  `Microsoft.Bcl.Cryptography` is pinned (NU1903) and `Microsoft.SourceLink.GitHub` 8.0.0 must go (NU1902).
- **No change needed:** the workflows (`ci.yaml`, `publish.yaml` and the default of `app-build.yaml` already install
  `10.0.x`), the documentation (it already names .NET 10), the target framework of the template (already `net10.0`), and
  the P01 spike. The spike takes its framework from `Directory.Build.props` and still builds. Do not change it:
  `P01-results.md` describes it as it ran, on .NET 9.

## Files

| File | Change |
|---|---|
| `Directory.Build.props` | `net10.0` |
| `Directory.Packages.props` | versions; one new pin |
| `templates/content/tinyapp/Directory.Packages.props` | versions |
| `src/PS.AppPlatform/Data/TenantQueryFilterConvention.cs` | the filter API of Entity Framework Core 10; named filters |
| `tests/PS.AppPlatform.Tests/TenantDataTests.cs` | one new test |
| `docs/multi-tenancy.md` | named filters |
| `infra/app.bicep` | `netFrameworkVersion` for new apps |
| `templates/test-template.sh` | a new package version for every run |

## Tasks

### 1. `Directory.Build.props`

```diff
@@ -1,5 +1,5 @@
 <Project>
   <PropertyGroup>
-    <TargetFramework>net9.0</TargetFramework>
+    <TargetFramework>net10.0</TargetFramework>
     <ImplicitUsings>enable</ImplicitUsings>
     <Nullable>enable</Nullable>
```

Leave `VersionPrefix` alone: P10 raises it.

### 2. Package versions

`Directory.Packages.props`:

```diff
@@ -14,6 +14,6 @@
 
   <ItemGroup Label="Data">
-    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="9.0.1" />
-    <PackageVersion Include="Microsoft.EntityFrameworkCore.SqlServer" Version="9.0.1" />
+    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="10.0.16" />
+    <PackageVersion Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.0.16" />
   </ItemGroup>
 
@@ -25,19 +25,22 @@
 
   <ItemGroup Label="Auth">
-    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="9.0.1" />
+    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.16" />
     <PackageVersion Include="Microsoft.Identity.Web" Version="4.19.0" />
+    <!-- Not used directly. The auth packages ask for 10.0.2, which has a known vulnerability (NU1903), and warnings are
+         errors here. Pinned through central transitive pinning. -->
+    <PackageVersion Include="Microsoft.Bcl.Cryptography" Version="10.0.16" />
   </ItemGroup>
 
   <ItemGroup Label="Test">
-    <PackageVersion Include="Microsoft.Extensions.Hosting" Version="10.0.0" />
+    <PackageVersion Include="Microsoft.Extensions.Hosting" Version="10.0.16" />
     <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
     <PackageVersion Include="xunit" Version="2.9.2" />
     <PackageVersion Include="xunit.runner.visualstudio" Version="2.8.2" />
-    <PackageVersion Include="Microsoft.EntityFrameworkCore.InMemory" Version="9.0.1" />
+    <PackageVersion Include="Microsoft.EntityFrameworkCore.InMemory" Version="10.0.16" />
     <PackageVersion Include="NSubstitute" Version="5.3.0" />
   </ItemGroup>
 
   <ItemGroup Label="Packaging">
-    <PackageVersion Include="Microsoft.SourceLink.GitHub" Version="8.0.0" />
+    <PackageVersion Include="Microsoft.SourceLink.GitHub" Version="10.0.405" />
   </ItemGroup>
 </Project>
```

`templates/content/tinyapp/Directory.Packages.props`:

```diff
@@ -19,6 +19,6 @@
 
   <ItemGroup Label="Data">
-    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="9.0.1" />
-    <PackageVersion Include="Microsoft.EntityFrameworkCore.SqlServer" Version="9.0.1" />
+    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="10.0.16" />
+    <PackageVersion Include="Microsoft.EntityFrameworkCore.SqlServer" Version="10.0.16" />
   </ItemGroup>
 
@@ -30,14 +30,14 @@
 
   <ItemGroup Label="Auth">
-    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.13" />
+    <PackageVersion Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="10.0.16" />
     <PackageVersion Include="Microsoft.Identity.Web" Version="4.19.0" />
     <!-- Transitive dependency of the auth packages. 10.0.0 has known vulnerabilities (NU1902/NU1903),
          and warnings are errors in this template. Pinned through central transitive pinning. -->
-    <PackageVersion Include="System.Security.Cryptography.Pkcs" Version="10.0.13" />
+    <PackageVersion Include="System.Security.Cryptography.Pkcs" Version="10.0.16" />
     <PackageVersion Include="Microsoft.Bcl.Cryptography" Version="10.0.16" />
   </ItemGroup>
 
   <ItemGroup Label="Packaging">
-    <PackageVersion Include="Microsoft.SourceLink.GitHub" Version="8.0.0" />
+    <PackageVersion Include="Microsoft.SourceLink.GitHub" Version="10.0.405" />
   </ItemGroup>
 </Project>
```

10.0.16 was the latest patch on 2026-12-29. Use these versions, also when a newer one exists.

### 3. `src/PS.AppPlatform/Data/TenantQueryFilterConvention.cs`

```diff
@@ -9,8 +9,11 @@
 /// Adds the tenant filter to every TenantEntity root in the finished model, however the entity
 /// got there (assembly discovery, DbSet, or configuration after base.OnModelCreating). An
-/// existing filter is AND-ed with it, never replaced.
+/// existing filter is AND-ed with it, never replaced; named filters of the app keep their names.
 /// </summary>
 internal sealed class TenantQueryFilterConvention(PlatformDbContext context) : IModelFinalizingConvention
 {
+    /// <summary>Used only on entities whose own filters have names.</summary>
+    internal const string TenantFilterName = "PS.AppPlatform.Tenant";
+
     public void ProcessModelFinalizing(
         IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> conventionContext)
@@ -32,11 +35,21 @@
                     Expression.Property(ctx, nameof(PlatformDbContext.CurrentTenantId))));
 
-            if (entityType.GetQueryFilter() is { } existing)
+            // EF does not allow a filter without a name next to named ones, so the tenant filter follows the app.
+            var declared = entityType.GetDeclaredQueryFilters();
+            if (declared.Any(f => !f.IsAnonymous))
             {
-                var existingBody = new ReplaceParameter(existing.Parameters[0], e).Visit(existing.Body);
-                body = Expression.AndAlso(body, existingBody);
+                entityType.SetQueryFilter(TenantFilterName, Expression.Lambda(body, e));
+            }
+            else
+            {
+                if (declared.SingleOrDefault()?.Expression is { } existing)
+                {
+                    var existingBody = new ReplaceParameter(existing.Parameters[0], e).Visit(existing.Body);
+                    body = Expression.AndAlso(body, existingBody);
+                }
+
+                entityType.SetQueryFilter(Expression.Lambda(body, e));
             }
 
-            entityType.SetQueryFilter(Expression.Lambda(body, e));
             entityType.Builder.HasIndex([nameof(TenantEntity.TenantId)]);
         }
```

An entity without a filter, or with one filter without a name, gets the same filter as before.

### 4. `tests/PS.AppPlatform.Tests/TenantDataTests.cs`

One test and its context class:

```diff
@@ -179,4 +179,31 @@
 
     [Fact]
+    public async Task NamedAppQueryFilter_KeepsTheTenantFilter_AlsoWhenTheAppIgnoresItsOwn()
+    {
+        var options = new DbContextOptionsBuilder<ContextWithNamedFilter>()
+            .UseInMemoryDatabase(Guid.NewGuid().ToString())
+            .AddInterceptors(new TenantSaveChangesInterceptor())
+            .Options;
+
+        using (var unscoped = new ContextWithNamedFilter(options))
+        {
+            unscoped.ApplyTenantScope(TenantScope.Disabled);
+            unscoped.Set<TenantNote>().AddRange(
+                new TenantNote { Id = Guid.NewGuid(), TenantId = TenantA, Content = "visible" },
+                new TenantNote { Id = Guid.NewGuid(), TenantId = TenantA, Content = "hidden" },
+                new TenantNote { Id = Guid.NewGuid(), TenantId = TenantB, Content = "visible" });
+            await unscoped.SaveChangesAsync();
+        }
+
+        using var scoped = new ContextWithNamedFilter(options);
+        scoped.ApplyTenantScope(TenantScope.For(TenantA));
+
+        Assert.Equal("visible", Assert.Single(scoped.Set<TenantNote>().ToList()).Content);
+        var all = scoped.Set<TenantNote>().IgnoreQueryFilters(["content"]).ToList();
+        Assert.Equal(2, all.Count);
+        Assert.All(all, note => Assert.Equal(TenantA, note.TenantId));
+    }
+
+    [Fact]
     public void NoneModeWithTenantEntity_Throws()
     {
@@ -327,4 +354,14 @@
     }
 
+    private class ContextWithNamedFilter(DbContextOptions<ContextWithNamedFilter> options)
+        : PlatformDbContext(options, new PlatformAssemblies())
+    {
+        protected override void OnModelCreating(ModelBuilder modelBuilder)
+        {
+            base.OnModelCreating(modelBuilder);
+            modelBuilder.Entity<TenantNote>().HasQueryFilter("content", n => n.Content != "hidden");
+        }
+    }
+
     private class TenantNote : TenantEntity
     {
```

### 5. `docs/multi-tenancy.md`

Under "How the filter is applied", replace the sentence "A query filter you add yourself is combined with it, never
replaced." by:

```markdown
A query filter you add yourself is combined with it, never replaced. If you give your filter a name, you can switch
it off with `IgnoreQueryFilters(["name"])` and the tenant filter stays on. `IgnoreQueryFilters()` without names
switches off both.
```

### 6. `infra/app.bicep`

```diff
@@ -158,4 +158,6 @@
     httpsOnly: true
     siteConfig: {
+      // The .NET of the app, the same as <TargetFramework>. Azure also starts a .NET 10 app without it (value v4.0).
+      netFrameworkVersion: 'v10.0'
       minTlsVersion: '1.2'
       functionAppScaleLimit: 200
```

This is for apps created from now on. It is not needed to start: an existing app that was built for `net10.0` runs with
the value `v4.0`. No Azure resource is changed in this step.

### 7. `templates/test-template.sh`

```diff
@@ -21,5 +21,8 @@
 
 version="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$repo/Directory.Build.props" | head -1)"
-platform="$version-templatetest"   # explicit, so it does not depend on the CI/local suffix rules
+# Explicit, so it does not depend on the CI/local suffix rules. New for every run: NuGet restores a version it has
+# seen before from its cache, and the test would then not see this checkout.
+platform="$version-templatetest.$(date +%s)"
+trap 'rm -rf "$work" "${NUGET_PACKAGES:-$HOME/.nuget/packages}"/ps.appplatform{,.functions}/"$platform"' EXIT
 echo "Packing PS.AppPlatform $platform into a local feed"
 dotnet pack "$repo/src/PS.AppPlatform/PS.AppPlatform.csproj" -c Release -p:Version="$platform" -o "$work/feed" >/dev/null
```

Without this the script can test the .NET 9 package of an earlier run. The file may have CRLF line endings: keep them.

## Verify

```bash
git grep -nE "net9\.0|\"9\.0\.[0-9]+\"" -- '*.props' '*.csproj' '*.yaml' '*.bicep' '*.sh' '*.cs'      # prints nothing
az bicep build --file infra/app.bicep --stdout 2>/dev/null | grep -c '"netFrameworkVersion": "v10.0"'   # prints 1
dotnet list AppPlatform.slnx package --vulnerable --include-transitive | grep -c "has no vulnerable packages"   # prints 7 (after the build)
```

Then run the .NET block of the standard commands, and after it, not at the same time (both build `src/`):

```bash
[ -d clients/node_modules ] || npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular --workspace @patrickschop/app-client-react
bash templates/test-template.sh | tail -1    # prints: All tenancy variants and the Angular front-end are as expected.
```

If the first build after the change reports errors about `net9.0` in `obj/`, run `dotnet restore AppPlatform.slnx` and
build again.

**Expected:**
- build: 0 warnings;
- Management.Tests: 97 passed;
- PS.AppPlatform.Tests: 251 passed, 0 skipped (1 new:
  `NamedAppQueryFilter_KeepsTheTenantFilter_AlsoWhenTheAppIgnoresItsOwn`).

The tests use an in-memory database. While planning, the queries of the management app that Entity Framework Core 10
translates differently (`Contains` over a list) were also run on SQL Server LocalDB, and gave the right results. That
check is not part of this step.

## Done when

- [ ] All commands print what is stated.
- [ ] CI is green, including the template job.

## Commit

```
P01b: the platform builds, tests and runs on .NET 10
```
