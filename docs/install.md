# Install

There are three ways to install the server. Each one gives you the command `camusdb-mcp`, except the
build from source.

## Native binary

Each [release](https://github.com/camusdb/camusdb-mcp/releases/latest) has one archive for each
platform. Each archive has one native binary, `camusdb-mcp`, that does not need .NET.

| Platform | Archive |
| --- | --- |
| Linux x64 | `camusdb-mcp-<version>-linux-x64.tar.gz` |
| Linux ARM64 | `camusdb-mcp-<version>-linux-arm64.tar.gz` |
| macOS on Apple silicon | `camusdb-mcp-<version>-osx-arm64.tar.gz` |
| macOS on Intel | `camusdb-mcp-<version>-osx-x64.tar.gz` |
| Windows x64 | `camusdb-mcp-<version>-win-x64.zip` |
| Windows ARM64 | `camusdb-mcp-<version>-win-arm64.zip` |

To install on Linux or macOS, download the archive for your platform. Then put `camusdb-mcp` in a
folder on your `PATH`. This example installs version 0.20.0 on macOS on Apple silicon:

```sh
curl -fsSL https://github.com/camusdb/camusdb-mcp/releases/download/v0.20.0/camusdb-mcp-0.20.0-osx-arm64.tar.gz | tar -xz
sudo mkdir -p /usr/local/bin
sudo mv camusdb-mcp-0.20.0-osx-arm64/camusdb-mcp /usr/local/bin/
camusdb-mcp --version
```

For another platform, replace each `osx-arm64` with the platform part of the archive name in the
table, for example `linux-x64`. For another version, replace each `0.20.0` with that version.

To install on Windows, extract the zip file and put `camusdb-mcp.exe` in a folder on your `PATH`.

- The Linux binaries need glibc 2.35 or later, for example Ubuntu 22.04 or Debian 12. They do not
  run on Alpine Linux, because Alpine uses musl and not glibc.
- The macOS binaries have no Apple Developer ID signature. If a web browser downloads the archive,
  macOS blocks the binary. Download the archive with `curl` as in the example. Or, after you extract
  the archive, run `xattr -d com.apple.quarantine camusdb-mcp`.
- `SHA256SUMS` in each release has the SHA-256 checksum of each archive.

## .NET tool

With .NET 10, you can install the server as a .NET tool:

```sh
dotnet tool install --global CamusDB.Mcp     # or: dotnet tool update --global CamusDB.Mcp
```

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
dotnet build camusdb-mcp.sln
```

The build writes the server to `CamusDB.Mcp/bin/Debug/net10.0/CamusDB.Mcp`. It needs .NET to run.

### Build a native binary

1. Install the C toolchain of your system:
   - macOS: the Xcode command line tools (`xcode-select --install`).
   - Ubuntu or Debian: `sudo apt-get install clang zlib1g-dev`
   - Windows: Visual Studio with the workload "Desktop development with C++".
2. Publish the server with **NativeAOT**, the .NET compiler that makes machine code:

   ```sh
   dotnet publish CamusDB.Mcp -c Release -p:PublishAot=true -p:PackAsTool=false -o out/native
   ```

The binary is `out/native/CamusDB.Mcp`, or `out/native/CamusDB.Mcp.exe` on Windows. It runs only on the
operating system and processor type that built it.

The build shows trim and AOT warnings for `Flurl`, `Flurl.Http` and `CamusDB.Client`. They are expected.
