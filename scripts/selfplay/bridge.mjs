import { BridgeClient, openWebSocket, readConnectionInfo } from "../../agent/src/bridge-client.ts";

export async function connect() {
  return new BridgeClient(await openWebSocket(readConnectionInfo(), 1500), 1500);
}

export async function call(client, name, args = {}, timeout) {
  const result = await client.callTool(name, args, timeout);
  const response = result.content.map(({ text }) => text).join("\n");
  if (result.isError) throw new Error(response);
  return response;
}

export async function readTool(client, name, args) {
  return JSON.parse(await call(client, name, args));
}
