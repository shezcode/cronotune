# Production image for the Angular client: build the bundle, serve it with nginx.
#
# Build context is the frontend/client/ folder:
#   docker build -f frontend/client/Dockerfile frontend/client

# ---------- build ----------
# VERIFY: pin this to the same Node major your dev container uses.
FROM node:22-alpine AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . .
RUN npm run build -- --configuration production

# ---------- runtime ----------
FROM nginx:alpine AS runtime

# VERIFY the output path. Angular 17+ emits dist/<project-name>/browser.
# Check your angular.json "outputPath" and your dist/ folder after a build,
# then correct the line below if needed.
COPY --from=build /app/dist/hitster-client/browser /usr/share/nginx/html
COPY nginx.conf /etc/nginx/conf.d/default.conf

EXPOSE 80
