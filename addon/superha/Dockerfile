ARG BUILD_FROM
FROM ${BUILD_FROM}

# app/ is filled by deploy-addon.ps1 (dotnet publish of src/SuperHA.Server) before the add-on is
# copied to Home Assistant, so nothing is compiled on the HA machine.
WORKDIR /app
COPY app/ /app/

ENV ASPNETCORE_URLS=http://0.0.0.0:8099 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_gcServer=0

ENTRYPOINT ["dotnet", "SuperHA.Server.dll"]
