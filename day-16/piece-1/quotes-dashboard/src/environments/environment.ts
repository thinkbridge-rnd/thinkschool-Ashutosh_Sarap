/**
 * Production. The API is reached through quotes-bff, which adds its Managed Identity token on the
 * server; the browser never sees that token. Replaced by environment.development.ts in development
 * builds and tests (fileReplacements in angular.json).
 */
export const environment = {
  apiBaseUrl: 'https://quotes-bff.proudtree-6bd67444.centralindia.azurecontainerapps.io/api',
};
