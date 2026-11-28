# Third-party notices

Steam Idle Manager is licensed under the [MIT License](LICENSE). The published
`SteamIdleManager.exe` also bundles the following libraries, each under its own
license:

| Library | Version | License | Source |
|---|---|---|---|
| SteamKit2 | 3.5.0 | LGPL-2.1-only | https://github.com/SteamRE/SteamKit |
| QRCoder | 1.9.0 | MIT | https://github.com/codebude/QRCoder |
| protobuf-net | 3.4.30 | Apache-2.0 | https://github.com/protobuf-net/protobuf-net |
| ZstdSharp.Port | 0.8.8 | MIT | https://github.com/oleg-st/ZstdSharp |
| System.IO.Hashing | 10.0.12 | MIT | https://github.com/dotnet/runtime |
| .NET 8 runtime | 8.0 | MIT | https://github.com/dotnet/runtime |

## SteamKit2 (LGPL-2.1)

SteamKit2 is used unmodified, as the NuGet package `SteamKit2` 3.5.0. Its full
source code is available at https://github.com/SteamRE/SteamKit, and the license
text at https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html.

Steam Idle Manager's own source code is public in this repository, so anyone can
rebuild the program against a modified version of SteamKit2 (change the package
reference in `src/SteamIdle.Core/SteamIdle.Core.csproj` and follow the build
steps in the README).
