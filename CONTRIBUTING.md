# Contributing

Build and run:

    dotnet build ElexonConsole.slnx -c Release
    dotnet run -c Release --project ElexonConsole -- --once
    dotnet test ElexonConsole.slnx -c Release

After refreshing `spec/elexon_spec.json`, regenerate the API catalog as `spec/README.md` describes.

Pull requests should build with no warnings and pass the CI smoke tests. Keep calculations in `Metrics/` pure, and show
published values as published. Contributions are accepted under GPL-3.0-or-later, the project licence.
