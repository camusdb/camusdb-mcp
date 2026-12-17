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

A version on nuget.org cannot be deleted. It can only be unlisted. Thus the push to nuget.org is the last
step, and it starts only when all the other steps pass.

A tag with a suffix, such as `v0.21.0-beta.1`, makes a prerelease on GitHub and on nuget.org. To make the
release for a tag that is already on GitHub, start the workflow by hand:

```sh
gh workflow run release.yml -f tag=v0.20.0
```

On a manual start, the scripts that pack the archives come from the branch that starts the workflow. The
binaries, `LICENSE.txt` and `README.md` come from the tag. If the release is already there, the workflow
replaces only its files. If the version is already on nuget.org, the push skips the package.

A native binary contains the .NET runtime. An update of .NET on the computer of a user does not change it,
so a security fix in .NET needs a new release.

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
