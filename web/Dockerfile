# syntax=docker/dockerfile:1
# The customer app, and the one web address it shares with the API. Build from web/.

FROM node:24-slim AS build
# A release comes with a list of what is in it (SBOM). The finished app doesn't say which packages it
# was made from, so they are listed from here.
ARG BUILDKIT_SBOM_SCAN_STAGE=true
WORKDIR /web
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml tsconfig.base.json ./
RUN npm install --global "$(node -p 'require("./package.json").packageManager')"
COPY apps/payzo/package.json apps/payzo/
COPY packages/ui/package.json packages/ui/
RUN pnpm install --frozen-lockfile --filter @payzo/app...
COPY packages/ui packages/ui
COPY apps/payzo apps/payzo
RUN pnpm --filter @payzo/app build

FROM caddy:2.11-alpine
# Caddy's image brings curl, which nothing here uses. What isn't there needs no repairs.
# Alpine repairs the other packages more often than Caddy's image is built again.
RUN apk del --no-network curl && apk upgrade --no-cache
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/apps/payzo/dist /srv
# A user without root rights. Caddy keeps nothing on disk here: no certificates, and no saved settings.
USER 65532:65532
# People, and banks.
EXPOSE 8080 8081
