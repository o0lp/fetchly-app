FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source
COPY NuGet.Config Directory.Build.props LICENSE.md THIRD-PARTY-NOTICES.md ./
COPY LICENSES LICENSES
COPY src/Fetchly.App.Core src/Fetchly.App.Core
COPY src/Fetchly.App.Cli src/Fetchly.App.Cli
RUN dotnet publish src/Fetchly.App.Cli -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/runtime:11.0
COPY --from=build /app /app
COPY --from=build /source/LICENSE.md /source/THIRD-PARTY-NOTICES.md /source/LICENSES /licenses/
WORKDIR /work
USER $APP_UID
ENTRYPOINT ["dotnet", "/app/Fetchly.App.Cli.dll"]
