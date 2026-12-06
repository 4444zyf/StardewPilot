#!/usr/bin/env node
import { createHash } from "node:crypto";
import { lstatSync, readdirSync, realpathSync, rmSync, writeFileSync } from "node:fs";
import { basename, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";
import { gamePids } from "./processes.mjs";
import { readJson } from "./files.mjs";
import { installedMod, realSaves } from "./paths.mjs";

const copyName = /^(?:Selfplay|Recheck)[\w-]*_\d+$/;

function info(path) {
  const root = lstatSync(path, { bigint: true });
  if (!root.isDirectory()) throw new Error("Expected a real directory.");
  const hash = createHash("sha256");
  let bytes = 0;
  function visit(relative, stat) {
    const kind = stat.isDirectory() ? "dir" : stat.isFile() ? "file" : stat.isSymbolicLink() ? "link" : "other";
    hash.update(JSON.stringify([relative, kind, ...[stat.dev, stat.ino, stat.size, stat.mtimeNs, stat.ctimeNs].map(String)]));
    if (kind === "dir") {
      for (const name of readdirSync(join(path, relative)).sort()) {
        const child = join(relative, name);
        visit(child, lstatSync(join(path, child), { bigint: true }));
      }
    } else {
      bytes += Number(stat.size);
    }
  }
  visit("", root);
  return { path, bytes, mtime: root.mtime.toISOString(), listingHash: hash.digest("hex") };
}

export function listCopies(parents) {
  return {
    version: 1,
    entries: parents.map(path => realpathSync(path)).flatMap(parent =>
      readdirSync(parent, { withFileTypes: true })
        .filter(entry => entry.isDirectory() && copyName.test(entry.name))
        .map(entry => info(join(parent, entry.name)))),
  };
}

export function deleteCopies(manifest, parents) {
  if (manifest?.version !== 1 || !Array.isArray(manifest.entries)) throw new Error("Invalid leftovers manifest.");
  const expected = new Set(parents.map(path => realpathSync(path)));
  for (const item of manifest.entries) {
    const path = item?.path;
    try {
      if (typeof path !== "string" || path !== resolve(path) || !expected.has(dirname(path)) || !copyName.test(basename(path))) {
        throw new Error("Path does not name a leftover under an expected parent.");
      }
      if (realpathSync(path) !== path) throw new Error("Path resolves through a symlink.");
      const current = info(path);
      if (current.mtime !== item.mtime || current.bytes !== item.bytes || current.listingHash !== item.listingHash) {
        throw new Error("Directory changed after listing.");
      }
    } catch (error) {
      console.warn(`Skipped ${JSON.stringify(path)}: ${error.message}`);
      continue;
    }
    rmSync(path, { recursive: true });
    console.log(`Removed ${path}`);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  try {
    const { values } = parseArgs({ options: {
      list: { type: "boolean" }, delete: { type: "boolean" }, yes: { type: "boolean" }, manifest: { type: "string" },
    } });
    const listing = values.list && !values.delete && !values.yes;
    if (!listing && !(values.delete && values.yes && !values.list && values.manifest)) {
      throw new Error("Use --list [--manifest FILE] or --delete --manifest FILE --yes.");
    }
    const parents = [realSaves(), join(installedMod(), "data")];
    if (listing) {
      const path = resolve(values.manifest ?? "leftovers-manifest.json");
      const manifest = JSON.stringify(listCopies(parents), null, 2) + "\n";
      writeFileSync(path, manifest, { flag: "wx", mode: 0o600 });
      console.log(manifest.trimEnd());
      console.log(`Manifest: ${path}`);
    } else {
      if (gamePids().length) throw new Error("Close SMAPI before removing leftover copies.");
      deleteCopies(readJson(resolve(values.manifest)), parents);
    }
  } catch (error) {
    console.error(`leftovers: ${error.message}`);
    process.exitCode = 1;
  }
}
