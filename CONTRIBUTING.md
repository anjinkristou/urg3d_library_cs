# Contributing

## Set up and verify

Install the .NET 10 SDK, work from a topic branch, and run from the repository root:

```powershell
dotnet restore Urg3d.slnx
dotnet build Urg3d.slnx -c Release --no-restore
dotnet test Urg3d.slnx -c Release --no-build
dotnet pack src/Urg3d -c Release --no-build -o artifacts/packages
```

Tests never connect to a physical sensor; network tests use localhost. To check against hardware, run the [samples](samples/README.md) with your sensor's address.

## Make a change

Keep public API names idiomatic C#. Document public members with XML comments and update the [API guide](docs/API.md) and examples when behavior changes. Add meaningful tests for new protocol behavior, malformed packets, cancellation or connection lifetime. Use explicit byte-order reads rather than native struct layouts.

Note the protocol source for new commands. For recorded fixtures, include firmware, settings and expected output, and remove serial numbers and network details.

Follow `.editorconfig`. Keep changes focused, preserve upstream notices, and add an entry under Unreleased in [CHANGELOG.md](CHANGELOG.md). Explain user-visible behavior and verification in the pull request.

