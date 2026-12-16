# Contributing

Thanks for taking a look. Frameinator is a small hobby project, so the most useful things are:

- **Bug reports.** Open an issue with your Frameinator version (bottom of the setup page), your Immich version, the
  tablet and browser you're using, and what happened. Relevant lines from `docker compose logs frameinator` help a
  lot; check them for anything private (addresses, keys) before posting.
- **Ideas.** Open an issue first to talk about it before writing a large change, so nobody's work goes to waste.
- **Pull requests** for fixes are welcome. Keep them focused on one thing.

## Building and testing

You need the .NET 11 SDK.

```bash
dotnet test SSR_Frameinator.Core.Tests
dotnet run --project SSR_Frameinator.AppHost   # runs the app under Aspire
```

Or build the container with `docker compose up -d --build`.

A few things to keep in mind:

- **The frame page must keep working on Safari 12** (an iPad Air 1). No modern JavaScript or CSS on the frame
  page; the setup page can use anything.
- **The browser never sees the Immich address or API key.** Everything goes through Frameinator's server.
- **Add or update tests** in `SSR_Frameinator.Core.Tests` for changes to the photo pool, settings, PIN or Immich
  client.

For testing without your own photos, `scripts/dev-immich` sets up a throwaway Immich with generated pictures.

By contributing, you agree that your contribution is licensed under the project's [MIT license](LICENSE).
