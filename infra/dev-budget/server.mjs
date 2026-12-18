import { createServer } from "node:http";
import { handle } from "./handler.mjs";

const { PROJECT_ID, REGION, SERVICE, PORT } = process.env;
const url = `https://run.googleapis.com/v2/projects/${PROJECT_ID}/locations/${REGION}/services/${SERVICE}`;
async function request(url, options) {
  const res = await fetch(url, { ...options, signal: AbortSignal.timeout(10000) });
  if (!res.ok) throw new Error("HTTP " + res.status);
  return res.json();
}

// Cloud Run authenticates the Pub/Sub push identity before invoking this handler.
createServer(async (req, res) => {
  if (req.method !== "POST" || req.url !== "/") return res.writeHead(404).end();
  try {
    let body = "";
    for await (const chunk of req) body += chunk;
    const api = async (query, patch) => {
      const token = await request("http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/token",
        { headers: { "Metadata-Flavor": "Google" } });
      return request(url + query, {
        method: patch ? "PATCH" : "GET",
        headers: { Authorization: "Bearer " + token.access_token, "Content-Type": "application/json" },
        body: JSON.stringify(patch),
      });
    };
    console.log(await handle(JSON.parse(body).message, process.env, api));
    res.writeHead(204).end();
  } catch (error) {
    console.error(/^HTTP \d+$/.test(error.message) ? error.message : "Budget processing failed");
    res.writeHead(503).end();
  }
}).listen(Number(PORT || 8080));
