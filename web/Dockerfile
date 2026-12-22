# syntax=docker/dockerfile:1
# The customer app, and the one web address it shares with the API. Build from web/.

FROM node:24-slim AS build
WORKDIR /web
RUN npm install --global pnpm@10.28.0
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml tsconfig.base.json ./
COPY apps/payzo/package.json apps/payzo/
RUN pnpm install --frozen-lockfile --filter @payzo/app
COPY apps/payzo apps/payzo
RUN pnpm --filter @payzo/app build

FROM caddy:2.11-alpine
COPY Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/apps/payzo/dist /srv
EXPOSE 8080
