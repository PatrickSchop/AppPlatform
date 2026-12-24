# Step P8: In-repo apps include the shims through the targets file

**Depends on:** P7.
**Container plan:** B6.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

A `PackageReference` consumer gets the `[Function]` shims through
`src/PS.AppPlatform.Functions/build/*.targets`, which NuGet imports automatically. It includes
`endpoints/*.cs` always, and `endpoints/tenancy/*.cs` only when `<PlatformTenancy>true</PlatformTenancy>`.

The in-repo apps use a `ProjectReference`, which does not import that file, so each one hand-lists
the globs:

| Project | Globs listed by hand |
|---|---|
| `samples/SampleApp/SampleApp.csproj` | `endpoints\*.cs` |
| `samples/MultiTenantSample/MultiTenantSample.csproj` | `endpoints\*.cs`, `endpoints\tenancy\*.cs` |
| `apps/Management/Management.csproj` | both (**not changed in this step**; the management plan does it) |

Two problems follow:
- a new shim folder added to the platform silently never reaches these apps;
- the in-repo apps never test the inclusion logic that consumers actually get.

This step adds one shared import file, uses it in both samples, and fixes the targets file's name.

## Tasks

### 1. Check and fix the targets file name

The file is committed as `src/PS.AppPlatform.Functions/build/Ps.AppPlatform.Functions.targets`
(lowercase `s` in `Ps`). `src/PS.AppPlatform.Functions/PS.AppPlatform.Functions.csproj` packs
`build\PS.AppPlatform.Functions.targets` (uppercase). NuGet auto-imports only
`build/<PackageId>.targets`, matched exactly. On Windows the mismatch is invisible. On Linux (CI) the
file system is case-sensitive.

1. Confirm the committed name: `git ls-files src/PS.AppPlatform.Functions/build`.
2. Rename it to match the package id. Git on Windows needs two moves for a case-only rename:

   ```bash
   git mv src/PS.AppPlatform.Functions/build/Ps.AppPlatform.Functions.targets src/PS.AppPlatform.Functions/build/tmp.targets
   git mv src/PS.AppPlatform.Functions/build/tmp.targets src/PS.AppPlatform.Functions/build/PS.AppPlatform.Functions.targets
   git ls-files src/PS.AppPlatform.Functions/build   # now PS.AppPlatform.Functions.targets
   ```

3. Search for other references to the old spelling:
   `grep -rn "Ps.AppPlatform.Functions.targets" --exclude-dir=node_modules --exclude-dir=bin --exclude-dir=obj .`.
   Fix any hit, docs included (the `.plans` folder is history: leave it).
4. Pack and check the entry name:

   ```bash
   dotnet pack src/PS.AppPlatform.Functions/PS.AppPlatform.Functions.csproj -c Release -o /tmp/p8pack
   unzip -l /tmp/p8pack/PS.AppPlatform.Functions.*.nupkg | grep targets
   ```

   **Expected:** `build/PS.AppPlatform.Functions.targets`. If `unzip` is missing, use
   `python -m zipfile -l <file>`.

Record in the progress file what the CI build produced before the fix, if you can tell from the
last CI artifact (`packages`). This is for the history only; the rename is right either way.

### 2. Shared import: `build/InRepoApp.targets` (new, at the repo root)

```xml
<Project>
  <!--
    For apps inside this repository, which reference the platform with a ProjectReference.
    A ProjectReference does not import a package's build/*.targets the way a PackageReference does,
    so import the shim targets directly: in-repo apps then get exactly the shims a package consumer
    gets, including the tenancy shims when the project sets <PlatformTenancy>true</PlatformTenancy>.

    Usage, at the end of the app's .csproj:
      <Import Project="$(MSBuildThisFileDirectory)..\..\build\InRepoApp.targets" />
    (adjust the relative path to the repo root).
  -->
  <Import Project="$(MSBuildThisFileDirectory)..\src\PS.AppPlatform.Functions\build\PS.AppPlatform.Functions.targets" />
</Project>
```

`$(MSBuildThisFileDirectory)` inside this file is the repo's `build\` folder, so `..\src\…` is
correct.

The item conditions in the targets file read `$(PlatformTenancy)`. MSBuild evaluates all properties
before any items, so the import works wherever it sits in the project. Put it at the end anyway, for
readability.

### 3. Use it in both samples

**`samples/SampleApp/SampleApp.csproj`:** delete the `<ItemGroup>` that contains
`<Compile Include="..\..\src\PS.AppPlatform.Functions\endpoints\*.cs" Visible="false" />`, together
with the comment block above it that explains the workaround. Add before `</Project>`:

```xml
  <Import Project="..\..\build\InRepoApp.targets" />
```

**`samples/MultiTenantSample/MultiTenantSample.csproj`:**
- delete the `<ItemGroup>` with both `<Compile Include=…endpoints…>` lines and its comment block;
- make sure `<PlatformTenancy>true</PlatformTenancy>` is in a `<PropertyGroup>`. Add it to the first
  one if it is missing;
- add the same `<Import>` before `</Project>`.

Do **not** change `apps/Management/Management.csproj`.

### 4. Prove the same functions are generated

Before changing the samples (do this first, then come back), capture the current metadata:

```bash
dotnet build samples/SampleApp -c Release
dotnet build samples/MultiTenantSample -c Release
find samples/SampleApp/bin/Release -name functions.metadata | head -1 | xargs grep -o '"name": *"[^"]*"' | sort > /tmp/p8-sample-before.txt
find samples/MultiTenantSample/bin/Release -name functions.metadata | head -1 | xargs grep -o '"name": *"[^"]*"' | sort > /tmp/p8-mt-before.txt
```

After the change, build again (`--no-incremental`) and write `…-after.txt` the same way. Then:

```bash
diff /tmp/p8-sample-before.txt /tmp/p8-sample-after.txt && echo SAME
diff /tmp/p8-mt-before.txt /tmp/p8-mt-after.txt && echo SAME
grep -c GetMyTenants /tmp/p8-mt-after.txt      # 1 or more: tenancy shims present
grep -c GetMyTenants /tmp/p8-sample-after.txt  # 0: SampleApp has no tenancy
```

**Expected:** `SAME` twice; `GetMyTenants` present in MultiTenantSample only. The metadata `name`
lines may contain binding names besides function names; that is fine, because both sides are
captured the same way. Paste the four results into the progress file.

If the shims are counted twice (duplicate type errors such as `CS0101`), a hand-listed
`<Compile Include>` is still present. Remove it.

### 5. Docs

- `src/PS.AppPlatform.Functions/README.md`: the section on `ProjectReference` must say that
  in-repo apps import `build/InRepoApp.targets`. Replace any instruction to list the globs by hand.
- Remove the workaround comment blocks from the sample `.csproj` files (done in task 3).

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release
dotnet test AppPlatform.slnx -c Release --no-build
bash templates/test-template.sh        # the packed package still injects the shims in a generated app
git ls-files src/PS.AppPlatform.Functions/build   # PS.AppPlatform.Functions.targets
```

**Expected:**
- 0 warnings and all tests pass;
- the template test ends with `All tenancy variants and the Angular front-end are as expected.`;
- the metadata diffs from task 4 print `SAME`.

## Done when

- [ ] The targets file is named `PS.AppPlatform.Functions.targets` in git and in the package.
- [ ] Both samples import `build/InRepoApp.targets` and list no shim globs by hand.
- [ ] Function metadata is identical before and after.
- [ ] The Functions README describes the in-repo import.

## Commit

```
P8: in-repo apps import the shim targets; targets file name matches the package id
```
