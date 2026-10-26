# Production image for the Angular client: build the bundle, serve it with nginx.
#
# Build context is the frontend/client/ folder:
#   docker build -f frontend/client/Dockerfile frontend/client

# ---------- build ----------
# Same Node major as the CI frontend job (.github/workflows/ci.yml).
FROM node:22-alpine AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . .
RUN npm run build -- --configuration production

# ---------- runtime ----------
FROM nginx:alpine AS runtime

# Angular 17+ emits dist/<project-name>/browser; this path was confirmed by a real build.
COPY --from=build /app/dist/cronotune-client/browser /usr/share/nginx/html
COPY nginx.conf /etc/nginx/conf.d/default.conf

EXPOSE 80
