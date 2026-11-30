# Contoso Travel Concierge Portal. The build context is the repository root (azure.yaml docker.context: ../../..), so
# global.json and Directory.*.props apply as they do locally. Dockerfile.dockerignore next to this file limits the
# context to what the image needs.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj src/shared/ContosoTravel.Shared/
COPY src/web/ContosoTravel.Web/ContosoTravel.Web.csproj src/web/ContosoTravel.Web/
# The platform runs linux/amd64 images. Restoring the projects first keeps the package layer cached between local
# builds until a project or props file changes; publish still restores, because a plain restore does not fetch
# everything a publish needs (without it, _framework/blazor.web.js is missing from the output).
RUN dotnet restore src/web/ContosoTravel.Web/ContosoTravel.Web.csproj -r linux-x64
COPY src/shared/ src/shared/
COPY src/web/ContosoTravel.Web/ src/web/ContosoTravel.Web/
# The project links these into the app: fixtures/ (receipt images and the rest) and portal-prompts.json.
COPY data/fixtures/ data/fixtures/
COPY data/portal-prompts.json data/
RUN dotnet publish src/web/ContosoTravel.Web/ContosoTravel.Web.csproj -c Release -r linux-x64 --self-contained false \
    -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
EXPOSE 8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "ContosoTravel.Web.dll"]
