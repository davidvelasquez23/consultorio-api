// Lanza el servidor MCP de Postgres leyendo DATABASE_URL desde el .env del proyecto.
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
process.loadEnvFile(path.join(root, ".env"));

const url = process.env.DATABASE_URL;
if (!url) {
  console.error("DATABASE_URL no está definida en .env");
  process.exit(1);
}

const child = spawn(`npx -y @modelcontextprotocol/server-postgres "${url}"`, {
  stdio: "inherit",
  shell: true,
});
child.on("exit", (code) => process.exit(code ?? 0));
