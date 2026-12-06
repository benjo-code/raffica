# Open XML SDK and System.IO.Packaging – third-party licenses

`DocumentFormat.OpenXml` 3.5.1 and `DocumentFormat.OpenXml.Framework` 3.5.1 (MIT). The NuGet packages contain no license file (the nuspec names the SPDX expression `MIT`); the repository has one.

- Source: `https://raw.githubusercontent.com/dotnet/Open-XML-SDK/3139fdfd27414548a41555f7848d5728f6e71a42/LICENSE` (commit from the nuspec)
- SHA-256 of the original file: `ed03ba352313a4ba7019d5bed4bd3218ac17f3e44442a3bb1aaff54dcca9a2bc`
- Taken over as `LICENSE`, unchanged except for LF line endings and without the byte order mark at the start of the file.

`System.IO.Packaging` 10.0.2 (MIT, the SDK reads the package through it). The package contains no license file either; it is the .NET library under the same .NET Foundation MIT text as the runtime, so its manifest entry uses `third-party/dotnet/LICENSE` and `third-party/dotnet/THIRD-PARTY-NOTICES.txt`. The `THIRD-PARTY-NOTICES.TXT` of the 10.0.2 package equals the stored one apart from the line endings (compared on 2026-12-07).
