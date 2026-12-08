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

## Documentation

The guides in `docs/`, the README files and the API reference generated from the XML comments are published as the [documentation site](https://anjinkristou.github.io/urg3d_library_cs/) by `.github/workflows/docs.yml` on every push to `main`. To preview it, run from the repository root:

```powershell
dotnet tool restore
dotnet docfx docfx.json --serve
```

Then open `http://localhost:8080/README.html`. The workflow builds with `--warningsAsErrors`, so fix any broken link it reports. Link to source files with absolute GitHub URLs: the site includes only the Markdown pages.

## Release

1. Set `<Version>` in `src/Urg3d/Urg3d.csproj` and move the Unreleased entries in [CHANGELOG.md](CHANGELOG.md) under that version and date.
2. Commit, then tag and push: `git tag v<version>` and `git push origin v<version>`. The tag must match `<Version>` with a `v` prefix.
3. The release workflow builds, tests, packs and creates a GitHub release with the package attached; versions with a suffix such as `-alpha.1` are marked as pre-releases. It then publishes to nuget.org through trusted publishing, using a policy on nuget.org for this repository and `release.yml`, so no API key is stored.

