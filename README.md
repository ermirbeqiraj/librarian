# librarian

An agent that knows everything about the documents you give it.

Drop PDFs (bills, receipts, contracts) in a folder. The Librarian reads each one, works out what
it is and stores its text — and the few facts that identify it — in Postgres. Then you ask it
questions in plain language, and it answers with the values and the passages they come from,
saying which ones were read by code and which by a model. Other agents can ask it too, over MCP.

How a document travels from the folder to the answer, and how the repo is driven, is in
[docs/architecture.md](docs/architecture.md); the other docs sit beside it in
[docs/](docs/) — code style, deploy runbook, vision.

## Where things are

| | |
|---|---|
| [`src/`](src/) | The Librarian: a .NET app — the brain and its ports (`librarian/`), the hosts, the tests. |
| `infra/` | Compose for the local services (Postgres, docling, the embedder), and the database setup. |
| [`docs/`](docs/) | How it is driven: a document's journey (architecture), code style, deploy runbook, vision. |

## License

MIT, see [LICENSE](LICENSE).
