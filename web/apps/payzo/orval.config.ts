import { defineConfig } from "orval"

type Schema = { properties?: Record<string, { format?: string }> }

export default defineConfig({
  payzo: {
    input: {
      target: "../../../openapi/payzo.json",
      override: {
        // Tags each call with the first part of its address, such as "sign-in" for
        // `/api/v1/sign-in/code`. And a time is only checked to be a text: Zod's pattern for it would be in every phone's
        // first download, and what isn't a time fails where it is read (`useDates`).
        transformer: (api) => {
          for (const [path, calls] of Object.entries(api.paths ?? {}))
            for (const call of Object.values(calls))
              (call as { tags: string[] }).tags = [path.split("/")[3]!]
          for (const { properties = {} } of Object.values(
            (api.components?.schemas ?? {}) as Record<string, Schema>,
          ))
            for (const property of Object.values(properties))
              if (property.format === "date-time") delete property.format
          return api
        },
      },
    },
    output: {
      // One file for each tag, so a screen brings only the calls it can make.
      mode: "tags",
      target: "src/shared/api/generated/payzo.ts",
      schemas: { path: "src/shared/api/generated/model", type: "zod" },
      client: "react-query",
      httpClient: "fetch",
      clean: true,
      override: {
        mutator: { path: "src/shared/api/request.ts", name: "request" },
        includeSchemaInArguments: true,
        // The small version of Zod. The first screen needs it, so every phone downloads it.
        zod: { variant: "mini" },
        fetch: {
          includeHttpResponseReturnType: false,
          runtimeValidation: true,
        },
      },
    },
  },
})
