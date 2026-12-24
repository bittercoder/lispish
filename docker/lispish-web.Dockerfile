# The image for running a program that serves HTTP: the ASP.NET Core runtime and lispish-web, with the program in /app.
# The build context is the folder that holds the packed tool:
#   dotnet pack src/Lispish.Web -c Release -o artifacts/packages -p:LispishVersion=0.2.0
#   docker build -f docker/lispish-web.Dockerfile --build-arg VERSION=0.2.0 artifacts/packages

# Unpacked on the machine that builds, as in lispish.Dockerfile.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS tool
ARG VERSION
COPY lispish-web.${VERSION}.nupkg /packages/
RUN dotnet tool install lispish-web --tool-path /tool --source /packages --version "$VERSION" \
    && cp -r /tool/.store/*/*/*/*/tools/*/any /lispish-web

FROM mcr.microsoft.com/dotnet/aspnet:11.0
LABEL org.opencontainers.image.source="https://github.com/bittercoder/lispish" \
      org.opencontainers.image.description="lispish-web on the ASP.NET Core runtime" \
      org.opencontainers.image.licenses="MIT"
# The base image sets a port, which (serve) replaces with its own address, and ASP.NET Core would warn each time.
ENV ASPNETCORE_HTTP_PORTS=
COPY --from=tool /lispish-web /opt/lispish-web
COPY --chmod=755 <<"EOT" /usr/local/bin/lispish-web
#!/bin/sh
exec dotnet /opt/lispish-web/lispish-web.dll "$@"
EOT
WORKDIR /app
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["lispish-web"]
