# PaperlessMCP

**Stop manually organizing your documents. Let AI do it.**

[![Build Status](https://ci.barrywalker.io/api/badges/3/status.svg)](https://ci.barrywalker.io/repos/3)
[![Latest Release](https://img.shields.io/github/v/release/barryw/PaperlessMCP)](https://github.com/barryw/PaperlessMCP/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

You've got a Paperless-ngx instance. You've got hundreds (thousands?) of documents. You *know* you should tag them, set correspondents, organize them properly. But who has time for that?

PaperlessMCP connects your Paperless-ngx to any MCP-compatible AI. Now instead of clicking through the UI, you just ask:

> "Find all my tax documents from 2023"
>
> "Tag these 50 invoices as 'Business Expense' and set the correspondent to 'Acme Corp'"
>
> "Upload this receipt and figure out what it is"
>
> "What documents am I missing from my insurance folder?"

It's Paperless-ngx on LLM steroids. An interface designed *specifically* for AI to manage your documents while you do literally anything else.

---

## What Can AI Do With Your Paperless?

Everything. Full CRUD on every entity type:

| You Say | AI Does |
|---------|---------|
| "Find receipts from Amazon over $100" | Searches documents with filters |
| "Tag all 2024 invoices as 'Tax Year 2024'" | Bulk updates dozens of docs at once |
| "Upload this PDF and file it appropriately" | Uploads, auto-tags, sets correspondent |
| "Delete all documents tagged 'Junk'" | Removes with confirmation (dry-run by default) |
| "Create a tag for medical records, make it red" | Creates tag with color |
| "Who sends me the most documents?" | Lists correspondents by document count |
| "Set up a storage path for legal documents" | Creates organized folder structure |

Tools covering:
- **Documents** — search, upload, download, update, delete, bulk operations, OCR reprocessing
- **Tags** — full CRUD with colors, matching rules, and hierarchical parents
- **Correspondents** — track who sends you stuff
- **Document Types** — classify invoices, receipts, contracts, whatever
- **Storage Paths** — organize files with smart templates
- **Custom Fields** — add your own metadata (dates, amounts, URLs, etc.)
- **Workflows** — inspect and change triggers and actions

All destructive operations require explicit confirmation. Bulk operations default to dry-run mode, so AI can't nuke your archive by accident.

---

## Is PaperlessMCP Right For You?

**Yes, if:**

- You run Paperless-ngx (self-hosted or cloud)
- You use any AI assistant that speaks MCP (Claude, or anything else supporting the protocol)
- You have a backlog of untagged documents and feel guilty about it
- You'd rather say "organize this" than click 47 buttons
- You want to query your documents in plain English
- You think computers should work for you, not the other way around

**No, if:**

- You don't use Paperless-ngx (this isn't a general document tool)
- You enjoy manually tagging documents (weirdo, but respect)
- You don't trust AI with your files (fair; destructive operations require confirmation, and bulk operations default to dry-run)

**The sweet spot:** You've got Paperless running, you've got an MCP-compatible AI, and you want them to be friends.

---

## Getting Started

### You'll Need

1. **A Paperless-ngx instance** with an API token
   *(Settings → Django Admin → Tokens → Create one for your user)*

2. **An MCP-compatible AI** (Claude Desktop, or anything speaking the protocol)

PaperlessMCP requests Paperless API version 9. CI runs live API tests against Paperless-ngx 2.20.14 and 3.5.1, covering the version still used in our cluster and the current 3.x release.

### Option 1: Docker (Recommended)

The fastest path from zero to talking to your documents.

[![Latest Release](https://img.shields.io/github/v/release/barryw/PaperlessMCP?label=latest)](https://github.com/barryw/PaperlessMCP/releases/latest)

```bash
docker run -d \
  --name paperless-mcp \
  --restart unless-stopped \
  -e PAPERLESS_BASE_URL=https://your-paperless.example.com \
  -e PAPERLESS_API_TOKEN=your-token-here \
  -p 5000:5000 \
  -v paperless-outbox:/home/mcp/outbox \
  ghcr.io/barryw/paperlessmcp:vX.Y.Z
```

> **Grab the version from the badge above.** The release pipeline also publishes `latest`, but pinning a versioned tag gives you a [reproducible deployment](https://vsupalov.com/docker-latest-tag/).

Published images support `linux/amd64` and `linux/arm64`; Docker selects the matching variant for your host.

Connect your MCP client to `http://localhost:5000/mcp` and start talking to your documents.

The `paperless-outbox` volume is where `paperless_documents_export_to_outbox` writes exported files. Without it the exports stay inside the container and no other process can reach them — see [Sharing the outbox with another MCP server](#sharing-the-outbox-with-another-mcp-server).

### Option 2: Claude Desktop

Add to your config file:

| OS | Path |
|----|------|
| macOS | `~/Library/Application Support/Claude/claude_desktop_config.json` |
| Windows | `%APPDATA%\Claude\claude_desktop_config.json` |

```json
{
  "mcpServers": {
    "paperless": {
      "command": "dotnet",
      "args": ["run", "--project", "/path/to/PaperlessMCP/PaperlessMCP", "--", "--stdio"],
      "env": {
        "PAPERLESS_BASE_URL": "https://your-paperless.example.com",
        "PAPERLESS_API_TOKEN": "your-token-here"
      }
    }
  }
}
```

Restart Claude Desktop. Look for the tools icon — Paperless should be there.

### Option 3: Claude Code

One command if you're already running the server somewhere:

```bash
# Connect to a running Streamable HTTP server
claude mcp add --transport http paperless http://localhost:5000/mcp
```

Or run from source with stdio:

```bash
claude mcp add --transport stdio paperless \
  -e PAPERLESS_BASE_URL=https://your-paperless.example.com \
  -e PAPERLESS_API_TOKEN=your-token-here \
  -- dotnet run --project /path/to/PaperlessMCP/PaperlessMCP -- --stdio
```

Verify it's there:

```bash
claude mcp list
```

### Option 4: LiteLLM Proxy

LiteLLM can register PaperlessMCP as a Streamable HTTP MCP server in `config.yaml`.

Start PaperlessMCP first using Docker, Kubernetes, or source, then add it to LiteLLM:

```yaml
mcp_servers:
  paperless:
    url: "http://paperless-mcp:5000/mcp"
    transport: "http"
    description: "Paperless-ngx document management"
```

Use a URL that the LiteLLM process can reach. In Docker Compose, set the host to the PaperlessMCP service name from that Compose file, such as `paperless-mcp`. If LiteLLM runs directly on the host and PaperlessMCP publishes port 5000, use `http://127.0.0.1:5000/mcp`.

Set `transport: "http"` explicitly for PaperlessMCP's `/mcp` endpoint. LiteLLM's MCP config defaults to `sse`, which is the wrong transport for this endpoint.

`PAPERLESS_API_TOKEN` belongs on the PaperlessMCP service; it is the token PaperlessMCP uses when calling Paperless-ngx. PaperlessMCP does not require an inbound token on `/mcp` unless you put a separate auth layer, such as a reverse proxy, in front of it.

For LiteLLM database-backed MCP storage, enable database storage in LiteLLM:

```yaml
general_settings:
  store_model_in_db: true
```

For static configuration, keep the server under the top-level `mcp_servers` key.

### Option 5: Kubernetes

For the homelabbers running k8s. We include ready-to-use manifests with Kustomize support.

```bash
# Clone and customize
git clone https://github.com/barryw/PaperlessMCP.git
cd PaperlessMCP/k8s

# Customize the checked-in manifests:
# - Set PAPERLESS_BASE_URL in secret.yaml.
# - Pin a versioned image tag in deployment.yaml.
# - The image is public, so remove imagePullSecrets unless your cluster
#   provides the referenced ghcr-secret.

# Create the API token secret (it is not managed by kustomization.yaml)
kubectl create secret generic paperless-token \
  --from-literal=token=your-api-token-here

# Deploy
kubectl apply -k .
```

[See the manifests](k8s/)

Includes: Deployment, Service, Ingress, base-URL Secret, and Kustomization. Tweak to taste.

### Option 6: From Source

For contributors and tinkerers:

```bash
git clone https://github.com/barryw/PaperlessMCP.git
cd PaperlessMCP
dotnet run --project PaperlessMCP             # Streamable HTTP on :5000
dotnet run --project PaperlessMCP -- --stdio  # stdio mode
```

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

---

## The Full Toolbox

Tools organized by what they touch.

<details>
<summary><strong>Documents</strong> — the main event</summary>

| Tool | What it does |
|------|--------------|
| `paperless_documents_search` | Find documents with full-text search and filters; `fullPerms=true` includes permission grants |
| `paperless_documents_get` | Get a document by ID with all metadata; `fullPerms=true` includes permission grants |
| `paperless_documents_upload` | Upload a document (base64) |
| `paperless_documents_upload_from_path` | Upload from a file path |
| `paperless_documents_update` | Update title, tags, correspondent, document type, or `storagePath` ID (`-1` clears the path) |
| `paperless_documents_set_permissions` | Set owner or selected user/group view and change grants |
| `paperless_documents_delete` | Delete a document (requires confirmation) |
| `paperless_documents_bulk_update` | Update multiple documents at once |
| `paperless_documents_download` | Get download, preview and thumbnail URLs; optionally inline tiny files as base64 |
| `paperless_documents_export_to_outbox` | Write a document's file into the shared outbox directory so another tool can attach it by path |
| `paperless_documents_preview` | Get preview URL |
| `paperless_documents_thumbnail` | Get thumbnail URL |
| `paperless_documents_reprocess` | Re-run OCR on a document |

For bulk custom fields, use `operation="modify_custom_fields"` and `customFields={"add_custom_fields":{"5":"value"},"remove_custom_fields":[6]}`. The existing dry-run and `confirm` rules still apply.

Permission lists omitted from `paperless_documents_set_permissions` stay unchanged. Pass `[]` to clear a selected list. Use `paperless_documents_get` with `fullPerms=true` to check results.

</details>

<details>
<summary><strong>Tags</strong> — organize everything</summary>

| Tool | What it does |
|------|--------------|
| `paperless_tags_list` | List all tags |
| `paperless_tags_get` | Get a tag by ID |
| `paperless_tags_create` | Create a tag with optional color, matching rules, and parent |
| `paperless_tags_update` | Update a tag, including changing or clearing its parent |
| `paperless_tags_delete` | Delete a tag |
| `paperless_tags_bulk_delete` | Delete multiple tags |

</details>

<details>
<summary><strong>Correspondents</strong> — who sends you stuff</summary>

| Tool | What it does |
|------|--------------|
| `paperless_correspondents_list` | List all correspondents |
| `paperless_correspondents_get` | Get a correspondent by ID |
| `paperless_correspondents_create` | Create with optional matching rules |
| `paperless_correspondents_update` | Update a correspondent |
| `paperless_correspondents_delete` | Delete a correspondent |
| `paperless_correspondents_bulk_delete` | Delete multiple correspondents |

</details>

<details>
<summary><strong>Document Types</strong> — invoices, receipts, contracts...</summary>

| Tool | What it does |
|------|--------------|
| `paperless_document_types_list` | List all document types |
| `paperless_document_types_get` | Get a document type by ID |
| `paperless_document_types_create` | Create with optional matching rules |
| `paperless_document_types_update` | Update a document type |
| `paperless_document_types_delete` | Delete a document type |
| `paperless_document_types_bulk_delete` | Delete multiple document types |

</details>

<details>
<summary><strong>Storage Paths</strong> — where things live</summary>

| Tool | What it does |
|------|--------------|
| `paperless_storage_paths_list` | List all storage paths |
| `paperless_storage_paths_get` | Get a storage path by ID |
| `paperless_storage_paths_create` | Create with path template |
| `paperless_storage_paths_update` | Update a storage path |
| `paperless_storage_paths_delete` | Delete a storage path |
| `paperless_storage_paths_bulk_delete` | Delete multiple storage paths |

</details>

<details>
<summary><strong>Custom Fields</strong> — your own metadata</summary>

| Tool | What it does |
|------|--------------|
| `paperless_custom_fields_list` | List all custom field definitions |
| `paperless_custom_fields_get` | Get a custom field by ID |
| `paperless_custom_fields_create` | Create a field (string, date, number, monetary, etc.) |
| `paperless_custom_fields_update` | Update a field definition |
| `paperless_custom_fields_delete` | Delete a field |
| `paperless_custom_fields_assign` | Queue a field value assignment without changing other fields |

</details>

<details>
<summary><strong>Workflows</strong> — automate document handling</summary>

| Tool | What it does |
|------|--------------|
| `paperless_workflows_list` | List workflows with triggers and actions |
| `paperless_workflows_get` | Get one workflow and its full rules |
| `paperless_workflows_create` | Create a workflow; disabled by default |
| `paperless_workflows_update` | Change name, order, enabled state, triggers, or actions |
| `paperless_workflows_delete` | Delete after `confirm=true` |

Create takes `name`, `triggers`, and `actions`. Example: `triggers=[{"type":3}]` (document updated) and `actions=[{"type":1,"assign_storage_path":5}]` (assign storage path ID 5). Paperless validates trigger and action fields. A workflow starts disabled; review its rules before setting `enabled=true`.

On update, omitted fields remain unchanged. Supplying `triggers` or `actions` replaces that entire array. Read the current workflow first and include IDs of entries you want to retain.

</details>

<details>
<summary><strong>Users &amp; Groups</strong> — find IDs for document permissions</summary>

| Tool | What it does |
|------|--------------|
| `paperless_users_list` | List visible users with IDs, usernames, and display names |
| `paperless_groups_list` | List visible groups with IDs and names |

</details>

<details>
<summary><strong>Health</strong> — is it alive?</summary>

| Tool | What it does |
|------|--------------|
| `paperless_ping` | Check connectivity and auth |
| `paperless_capabilities` | List supported features |

</details>

---

## Configuration

Environment variables. That's it. No config files to manage.

| Variable | Required | Default | Description |
|----------|:--------:|---------|-------------|
| `PAPERLESS_BASE_URL` | Yes | — | Your Paperless-ngx URL |
| `PAPERLESS_API_TOKEN` | Yes | — | API token for authentication |
| `MCP_PORT` | | `5000` | Port for Streamable HTTP mode |
| `MCP_STATELESS` | | `false` | Serve each HTTP request without a stored MCP session. Stale `Mcp-Session-Id` headers are ignored so clients can continue after a server restart |
| `MCP_RELAX_ACCEPT_HEADER` | | `false` | Normalize `/mcp` POST `Accept` headers for clients that cannot send both Streamable HTTP media types |
| `MCP_TOOL_ALLOWLIST` | | All tools | Comma-separated exact tool names advertised in `tools/list`. Limits tool definitions sent to small local models. Invalid names return a clear error on discovery |
| `MAX_PAGE_SIZE` | | `100` | Upper bound for paginated Paperless-ngx requests made by this server |
| `HTTP_TIMEOUT_SECONDS` | | `30` | Timeout for requests to Paperless-ngx. Raise it if large full-text searches time out |
| `PAPERLESS_OUTBOX_DIR` | | `/home/mcp/outbox` | Directory `paperless_documents_export_to_outbox` writes into. Mount it as a shared volume or the exports are unreachable outside the container |
| `MAX_INLINE_BASE64_BYTES` | | `12288` | Upper bound (in bytes) on the file size `paperless_documents_download` will inline as base64 when `returnBase64=true`. Kept small by default because base64 inflates the payload by ~4/3 and it must fit the model's tool-output budget; raise it if your client can handle larger inline files, or keep using `paperless_documents_export_to_outbox` for big files |
| `PAPERLESS_MCP_MAX_INLINE_MB` | | — | Optional MiB limit for inline downloads (for example, `32` means 32 MiB). Valid positive values override `MAX_INLINE_BASE64_BYTES`; absent, invalid, or overflowing values leave the byte setting in effect |

The server supports MCP `2026-07-28` over stdio and HTTP and still accepts older `2025-11-25` clients. By default, older HTTP clients retain sessions while newer clients use stateless requests.

Aliases supported: `PAPERLESS_URL` and `PAPERLESS_TOKEN` also work if that's your style, and `OUTBOX_DIR` is accepted for `PAPERLESS_OUTBOX_DIR`.

### Sharing the outbox with another MCP server

`paperless_documents_export_to_outbox` downloads a document server-side and writes it to `PAPERLESS_OUTBOX_DIR`, returning `{path, filename, mime_type, size_bytes}`. The point is that the bytes never travel through the model's context: another tool (a mail server that attaches files by path, say) reads the file directly.

That only works if both containers see the same directory. Mount one volume into both, and make sure the path the other server is told to read matches the path it sees:

```yaml
services:
  paperless-mcp:
    image: ghcr.io/barryw/paperlessmcp:vX.Y.Z
    environment:
      PAPERLESS_BASE_URL: https://your-paperless.example.com
      PAPERLESS_API_TOKEN: your-token-here
      PAPERLESS_OUTBOX_DIR: /home/mcp/outbox
    ports:
      - "5000:5000"
    volumes:
      - outbox:/home/mcp/outbox

  some-other-mcp:
    image: example/other-mcp:latest
    volumes:
      - outbox:/home/mcp/outbox

volumes:
  outbox:
```

Two things to know before you rely on it:

- **Names carry the document id.** A derived name gets the id inserted before the extension (`invoice.pdf` becomes `invoice_42.pdf`), so two documents whose file has the same name cannot overwrite each other. Re-exporting the same document replaces its own file. A `filename` you pass yourself is used as given, so repeated exports under one name do replace each other.
- **The archived version is named as such.** With `original=false` (the default) Paperless serves the archived PDF, so the export is named after the archived file rather than after a `.jpg` or `.docx` original. Pass `original=true` to get the uploaded file under its own name.
- **Exports appear whole.** The download is streamed to a temporary file in the outbox and renamed into place, so a reader on the other side of the volume never picks up a half-written file, and a symlink planted at the destination is replaced rather than written through.
- **The directory must be writable by the container user.** The image runs as root unless you override it, so exports land in a bind mount owned by root — if the consuming container runs as a non-root user, set `PAPERLESS_OUTBOX_DIR` to a directory both can write, or fix the ownership yourself. The directory is created on first export, and a failure surfaces there rather than at startup.

### LocalAI Compatibility

Streamable HTTP clients are expected to send `Accept: application/json, text/event-stream` on `/mcp` POST requests. Some clients cannot configure that header. Set `MCP_RELAX_ACCEPT_HEADER=true` to have PaperlessMCP normalize missing or incomplete `Accept` headers before the MCP SDK handles the request.

For Open WebUI with a small Ollama model, use native function calling and expose only tools needed for a chat. For correspondent lookup, set `MCP_TOOL_ALLOWLIST=paperless_correspondents_list,paperless_correspondents_get` on PaperlessMCP, then restart the server and reconnect Open WebUI. This reduces tool schemas sent to the model; it does not reduce result data. Keep `pageSize` modest (for example, 10 or 15) and raise Ollama's context window only if the selected model and available memory can support it. Tool selection and model speed also depend on Open WebUI and Ollama, so the reported 40,000-token prompt cannot be attributed to correspondent results alone.

---

## Support the Project

If PaperlessMCP saves you time, consider supporting development:

[![GitHub Sponsors](https://img.shields.io/github/sponsors/barryw?style=for-the-badge&logo=github&label=Sponsor)](https://github.com/sponsors/barryw)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support-ff5e5b?style=for-the-badge&logo=ko-fi)](https://ko-fi.com/barryw)

Every bit helps keep the lights on and the commits flowing.

---

## Contributing

Yes please. We use trunk-based development with conventional commits.

```bash
git clone https://github.com/barryw/PaperlessMCP.git
cd PaperlessMCP
dotnet build
dotnet test
```

**The rules:**
- Conventional commits (`feat:`, `fix:`, `docs:`, etc.) — versions bump automatically
- Tests pass or it doesn't merge
- Destructive operations need `confirm=true`; bulk operations default to dry-run

See [CONTRIBUTING.md](CONTRIBUTING.md) for the full rundown.

---

## License

[MIT](LICENSE) — do whatever you want, just don't blame me.

---

## Acknowledgments

- [Paperless-ngx](https://github.com/paperless-ngx/paperless-ngx) — the document system that makes this worth building
- [Model Context Protocol](https://modelcontextprotocol.io/) — the glue between AI and everything else
- Everyone who's ever felt guilty about their untagged documents
