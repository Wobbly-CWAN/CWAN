# Fork-only (Wobbly-CWAN): build and test environment for the full CKAN build.
#
# It mirrors upstream's Linux CI job (GitHub's ubuntu-22.04 runner):
#   - Mono 6.12 with msbuild, from the mono-project "stable-focal" repo,
#     installed the same way as actions/runner-images does for 22.04
#   - .NET 10 SDK
#   - xvfb for the WinForms GUI tests
#
# The image holds only the toolchain. The repo is bind-mounted at run time,
# so build outputs land in the working tree. See CWAN.md for the commands.
FROM docker.io/library/ubuntu:22.04

ENV DEBIAN_FRONTEND=noninteractive \
    LANG=C.UTF-8 \
    DOTNET_ROOT=/usr/share/dotnet \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
        ca-certificates curl gnupg git tzdata \
        xvfb xauth fontconfig fonts-dejavu-core \
        libicu70 libssl3 zlib1g \
 && curl -fsSL https://download.mono-project.com/repo/xamarin.gpg \
        | gpg --dearmor -o /usr/share/keyrings/mono-official-stable.gpg \
 && echo "deb [signed-by=/usr/share/keyrings/mono-official-stable.gpg] https://download.mono-project.com/repo/ubuntu stable-focal main" \
        > /etc/apt/sources.list.d/mono-official-stable.list \
 && apt-get update \
 && apt-get install -y --no-install-recommends mono-complete libgdiplus \
 && rm -rf /var/lib/apt/lists/*

RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
 && bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$DOTNET_ROOT" \
 && ln -s "$DOTNET_ROOT/dotnet" /usr/bin/dotnet \
 && rm /tmp/dotnet-install.sh \
 && dotnet --info \
 && mono --version \
 && msbuild -version
