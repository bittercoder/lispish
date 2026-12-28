# The image for building with Lispish: the .NET SDK and the lispish tool.
# The build context is the folder that holds the packed tool:
#   dotnet pack src/Lispish -c Release -o artifacts/packages -p:LispishVersion=0.2.0 -p:LispishReadyToRun=true
#   docker build -f docker/lispish.Dockerfile --build-arg VERSION=0.2.0 artifacts/packages

# DOTNET is 11.0, or 10.0 for the images tagged -net10.0.
ARG DOTNET=11.0

# Unpacked on the machine that builds, whatever the image is for, so nothing has to be run under emulation.
FROM --platform=$BUILDPLATFORM busybox:stable AS tool
ARG VERSION
ARG TARGETARCH
ARG DOTNET
COPY lispish.linux-x64.${VERSION}.nupkg /amd64.nupkg
COPY lispish.linux-arm64.${VERSION}.nupkg /arm64.nupkg
# A tool package for one platform holds a build for each framework in tools/<framework>/<platform>.
RUN unzip -q "/$TARGETARCH.nupkg" "tools/net$DOTNET/*" -d /package \
    && mv /package/tools/net$DOTNET/linux-* /lispish \
    && chmod -R a+rX /lispish

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET}
LABEL org.opencontainers.image.source="https://github.com/bittercoder/lispish" \
      org.opencontainers.image.description="The .NET SDK with the lispish command" \
      org.opencontainers.image.licenses="MIT"
COPY --from=tool /lispish /opt/lispish
# A script gives the command its name, lispish. The package's own launcher is named Lispish, and unzip leaves it
# without the right to run.
COPY --chmod=755 <<"EOT" /usr/local/bin/lispish
#!/bin/sh
exec dotnet /opt/lispish/Lispish.dll "$@"
EOT
WORKDIR /app
ENTRYPOINT ["lispish"]
