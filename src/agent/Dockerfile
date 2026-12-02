# Contoso Travel Concierge hosted agent. The build context is the repository root (azure.yaml
# docker.context: ../..), so global.json and Directory.*.props apply as they do locally.
# Dockerfile.dockerignore next to this file limits the context to what the image needs.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/agent/ContosoTravel.Agent.Tools/ src/agent/ContosoTravel.Agent.Tools/
COPY src/agent/ContosoTravel.Agent/ src/agent/ContosoTravel.Agent/
# The platform runs linux/amd64 images. ReadyToRun must be set at restore time too (NETSDK1094),
# so restore and publish run as one step.
RUN dotnet publish src/agent/ContosoTravel.Agent/ContosoTravel.Agent.csproj -c Release -r linux-x64 \
    --self-contained false -p:PublishReadyToRun=true -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# Every configuration folder, so an agent version can select any of them with OPTIMIZATION_CANDIDATE_ID.
COPY src/agent/.agent_configs ./.agent_configs
COPY data/fixtures ./fixtures
# COPY keeps the files' host modes, and on macOS and Linux azd ai agent optimize apply writes candidate files as 0600,
# which the non-root user below couldn't read. Let it read every configuration and fixture.
RUN chmod -R a+rX .agent_configs fixtures
# The agent server listens on PORT, 8088 unless the platform sets another. Clearing the image's
# 8080 default keeps Kestrel from warning that it overrides it.
ENV ASPNETCORE_HTTP_PORTS=
EXPOSE 8088
USER $APP_UID
ENTRYPOINT ["dotnet", "ContosoTravel.Agent.dll"]
