// Lanza el servidor MCP de Postgres leyendo DATABASE_URL desde el .env del proyecto.
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import path from "node:path";

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const envPath = path.join(root, ".env");
try {
  process.loadEnvFile(envPath);
} catch (err) {
  if (err.code !== "ENOENT") throw err;
  // Sin .env: se admite DATABASE_URL definida en el entorno del sistema.
  if (!process.env.DATABASE_URL) {
    console.error(`No existe ${envPath}. Copie .env.example a .env y defina DATABASE_URL.`);
    process.exit(1);
  }
}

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
