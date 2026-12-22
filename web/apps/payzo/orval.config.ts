import { defineConfig } from "orval"

export default defineConfig({
  payzo: {
    input: "../../../openapi/payzo.json",
    output: {
      target: "src/shared/api/generated/payzo.ts",
      schemas: { path: "src/shared/api/generated/model", type: "zod" },
      client: "react-query",
      httpClient: "fetch",
      clean: true,
      override: {
        mutator: { path: "src/shared/api/request.ts", name: "request" },
        includeSchemaInArguments: true,
        fetch: {
          includeHttpResponseReturnType: false,
          runtimeValidation: true,
        },
      },
    },
  },
})
