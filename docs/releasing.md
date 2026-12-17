# Releasing

Each release has two parts: a GitHub release with one native binary for each platform, and the .NET tool
package `CamusDB.Mcp` on nuget.org.

## Make a release

1. Change `<Version>` in `CamusDB.Mcp/CamusDB.Mcp.csproj`.
2. Commit the change on `main`.
3. Tag the commit with the version and a `v` before it: `git tag -a v0.20.0 -m "camusdb-mcp 0.20.0"`.
4. Push the commit and the tag.

The workflow `.github/workflows/release.yml` starts when the tag arrives on GitHub. It does these steps:

1. It checks that the tag and `<Version>` have the same version.
2. It calls the NativeAOT workflow for the tag, so each binary passes the smoke test before the release
   gets it.
3. At the same time, it runs the unit tests for the tag and packs the .NET tool. It installs the tool from
   the package and runs `camusdb-mcp --version`.
4. It packs each binary with `LICENSE.txt` and `README.md` into an archive
   (`scripts/package_release.py`). It also writes `SHA256SUMS` and the release notes.
5. It runs `camusdb-mcp --version` from the Linux x64 archive.
6. It publishes the GitHub release.
7. It publishes the package `CamusDB.Mcp` on nuget.org.
8. It checks that the package on nuget.org is the package from step 3
   (see [The check of the package on nuget.org](#the-check-of-the-package-on-nugetorg)).

A version on nuget.org cannot be deleted. It can only be unlisted. Thus the push to nuget.org starts only
when all the steps before it pass.

Do not upload the package by hand. nuget.org keeps the first package that it gets for a version, so it then
refuses the package of the workflow.

A tag with a suffix, such as `v0.21.0-beta.1`, makes a prerelease on GitHub and on nuget.org. To make the
release for a tag that is already on GitHub, start the workflow by hand:

```sh
gh workflow run release.yml -f tag=v0.20.0
```

On a manual start, the scripts that pack the archives come from the branch that starts the workflow. The
binaries, `LICENSE.txt` and `README.md` come from the tag. If the release is already there, the workflow
replaces only its files. If the version is already on nuget.org, the push skips the package, and the last
job compares the two packages.

A native binary contains the .NET runtime. An update of .NET on the computer of a user does not change it,
so a security fix in .NET needs a new release.

## The check of the package on nuget.org

The push passes when nuget.org already has the version, so it does not show where that package came from.
The `verify` job finds this. It runs `scripts/check_nuget_package.py`, which downloads the version from
nuget.org and compares each file in it with the package of the workflow. It does not compare
`.signature.p7s`, because nuget.org adds that file to each package.

nuget.org shows a new version only after it validates the package. This can take more than 30 minutes. The
job waits up to 60 minutes.

If the job fails, read its log:

- **The job could not get the package.** The check did not run. Wait until nuget.org shows the version, and
  then run the failed job again: `gh run rerun <run-id> --failed`.
- **Files are not the same.** The package on nuget.org came from another build. One cause is an upload by
  hand. Another cause is a manual start for an older tag: a newer .NET SDK makes a different
  `CamusDB.Mcp.dll` from the same commit. If you do not know the source of the package, unlist the version
  and release a new one.

## The NativeAOT workflow

The workflow `.github/workflows/native-aot.yml` publishes the binary for six platforms on each push to
`main` and on each pull request: linux-x64, linux-arm64, osx-arm64, osx-x64, win-x64 and win-arm64.
NativeAOT does not compile for another operating system, so each platform builds on its own runner. The
workflow keeps each binary as an artifact for 14 days.

Each job then runs the smoke test, `scripts/aot_smoke.py` (see
[Testing](testing.md#test-the-native-binary)). `CamusDB.Server` 0.20.2 has no RocksDB library for Windows
ARM64, so the server does not start there. In that job, the tests that need a server skip.

## NuGet trusted publishing

The `nuget` job uses trusted publishing. GitHub gives the job an OIDC token: a signed token that tells
nuget.org which repository and which workflow run the job. nuget.org exchanges the token for an API key
that is valid for one hour. The repository keeps no API key.

Do these steps one time, before the first release:

1. Sign in to nuget.org with the account that owns the CamusDB packages.
2. Click your user name, then click **Trusted Publishing**.
3. Add a policy with these values:
   - Repository Owner: `camusdb`
   - Repository: `camusdb-mcp`
   - Workflow File: `release.yml`
   - Environment: empty
   - Glob Patterns and Packages: `CamusDB.Mcp`, so the policy applies to this package only
4. Add the repository secret `NUGET_USER` with the nuget.org user name of the policy. Use the profile
   name, not the email address. This step needs the admin role on the repository:

   ```sh
   gh secret set NUGET_USER --repo camusdb/camusdb-mcp
   ```

If the secret is not there, the `nuget` job stops with an error before the push. If you rename
`release.yml`, change the Workflow File of the policy too.
