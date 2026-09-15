# Base images published by Microsoft for dev containers. They include git,
# a non-root "vscode" user, and the usual shell tooling.
#
# VERIFY: confirm this tag exists before your first build. Check
# https://mcr.microsoft.com/en-us/product/devcontainers/dotnet/tags
# If 10.0 is not published yet, fall back to 1-9.0-bookworm.
FROM mcr.microsoft.com/devcontainers/dotnet:2-10.0-noble

# Extra CLI tools. Keep this list short — every addition is more surface area
# and a slower rebuild.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        postgresql-client \
        ripgrep \
        jq \
    && apt-get clean \
    && rm -rf /var/lib/apt/lists/*

# Node is installed by the devcontainer "node" feature (see devcontainer.json),
# which runs AFTER this Dockerfile. That is why Claude Code and the Angular CLI
# are installed in post-create.sh instead of here — npm does not exist yet at
# this point in the build.

USER vscode
