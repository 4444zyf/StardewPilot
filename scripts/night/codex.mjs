import { constants, accessSync, realpathSync } from "node:fs";
import { delimiter, join } from "node:path";

const toml = JSON.stringify;

export function codexExecutable(path) {
  for (const dir of path.split(delimiter)) {
    const candidate = join(dir, "codex");
    try {
      accessSync(candidate, constants.X_OK);
      return realpathSync(candidate);
    } catch {}
  }
  throw new Error("Codex CLI is missing from PATH.");
}

export function sandboxArguments(executable, role, readable) {
  const filesystem = [`":root"="deny"`, `":minimal"="read"`,
    `":workspace_roots"={"."="${role === "fix" ? "write" : "read"}"}`,
    ...[...new Set([executable, ...readable])].map(path => `${toml(path)}="read"`)];
  return ["-c", 'default_permissions="night"',
    "-c", `permissions.night.filesystem={${filesystem.join(",")}}`,
    "-c", "permissions.night.network.enabled=false"];
}

export function codingArguments(sandbox, shell) {
  const disabled = ["apps", "plugins", "hooks", "browser_use", "browser_use_external",
    "computer_use", "multi_agent", "multi_agent_v2", "image_generation", "view_image", "goals",
    "auth_elicitation", "request_permissions_tool", "daemon_auto_start"];
  return ["-a", "never", "exec", "--ignore-user-config", "--ignore-rules", "--ephemeral", "--json",
    ...disabled.flatMap(feature => ["--disable", feature]), "--enable", "skip_host_skill_discovery",
    ...sandbox, "-c", "mcp_servers={}", "-c", 'web_search="disabled"',
    "-c", "analytics.enabled=false", "-c", 'shell_environment_policy.inherit="none"',
    "-c", `shell_environment_policy.set={${Object.entries(shell).map(([key, value]) =>
      `${key}=${toml(value)}`).join(",")}}`, "-"];
}

export function codexProcess(executable, argv, cwd, writable) {
  // The model client needs the provider connection and its own private state.
  // Its command tools enter a second sandbox with the role's stricter permissions.
  return ["bwrap", ["--unshare-user", "--unshare-pid", "--die-with-parent",
    "--ro-bind", "/", "/", "--proc", "/proc", "--dev", "/dev",
    ...writable.flatMap(path => ["--bind", path, path]), "--chdir", cwd, executable, ...argv]];
}

