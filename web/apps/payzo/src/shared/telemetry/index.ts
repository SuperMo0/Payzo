import { DocumentLoadInstrumentation } from "@opentelemetry/browser-instrumentation/experimental/document-load"
import { FetchInstrumentation } from "@opentelemetry/browser-instrumentation/experimental/fetch"
import { startBrowserSdk } from "@opentelemetry/browser-sdk"

// Records page loads and API calls. Each call carries its trace id to the server, so one trace
// shows a tap all the way to the database.
startBrowserSdk({
  serviceName: "payzo-app",
  logLevel: "WARN",
  traces: {
    exportConfig: {
      url: new URL("/telemetry/v1/traces", window.location.origin).href,
    },
  },
  instrumentations: [
    new DocumentLoadInstrumentation(),
    new FetchInstrumentation({
      // Only checks the connection. See shared/connection.
      ignoreUrls: [new URL("/", window.location.origin).href],
    }),
  ],
})
