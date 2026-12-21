# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
# The packages first, so that a change in the code does not fetch them again.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Sira.Core/Sira.Core.csproj src/Sira.Core/
COPY src/Sira.Samples/Sira.Samples.csproj src/Sira.Samples/
COPY src/Sira.Api/Sira.Api.csproj src/Sira.Api/
RUN dotnet restore src/Sira.Api
COPY .editorconfig ./
COPY src src
RUN dotnet publish src/Sira.Api -c Release --no-restore -o /app

# Not the "chiseled" image: Arabic text has to be normalised, and that needs ICU.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# No dump of the memory after a crash: it would contain CVs.
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_DbgEnableMiniDump=0 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_gcServer=0 \
    PORT=4014
USER $APP_UID
EXPOSE 4014
HEALTHCHECK --interval=30s --timeout=5s --start-period=90s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/$PORT && printf 'GET /api/health HTTP/1.0\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["./Sira.Api"]
