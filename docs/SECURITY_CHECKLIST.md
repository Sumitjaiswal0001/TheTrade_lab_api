# MyTradeLab — Security & Compliance Checklist

---

## 1. Zero Live Execution Invariant (Hard Rule)
- [x] **No Broker Execution APIs:** The backend contains **zero** dependencies or code calling `OrderSend`, `OrderModify`, `OrderClose`, or broker trading methods.
- [x] **Read-Only Data Connections:** All connections to MetaTrader 5 or broker terminals are read-only (fetching history, ticks, and account balance/equity).
- [x] **No Broker Credentials Required:** The application never asks for, stores, or transmits broker master or trading passwords. Investor (read-only) passwords or local terminal IPC sockets are used exclusively.

---

## 2. Secrets Management & Configuration Safety
- [x] **Zero Hardcoded Secrets:** Configuration files (`appsettings.json`, `environment.ts`) contain placeholders only.
- [x] **Git Exclusion:** `.gitignore` actively excludes `.env`, `appsettings*.local.json`, `appsettings.Production.json`, user secrets, and certificate files (`*.pfx`, `*.pem`).
- [x] **Redaction Policy:** Logs, audit reports, and error messages redact sensitive connection details.

---

## 3. Database Isolation & Safety
- [x] **Instance Isolation:** All operations on SQL Server instance `.\SQLEXPRESS01` are restricted to the designated `MyTradeLab` catalog.
- [x] **Neighbor Protection:** Nine existing unrelated databases (`Mmnetralaya`, `SchoolofLearning`, `Priyal`, etc.) are protected from migration, modification, or querying.
- [x] **No Phase 1 Database Alterations:** Zero schema changes, migrations, or table drops are permitted during environment readiness and foundation phases.

---

## 4. Local-First & AI Privacy
- [x] **Local AI Processing:** LLM prompts and trade journal reviews run locally via Ollama. No trading data, balances, or psychological notes are sent to external cloud AI APIs.
- [x] **Air-Gapped Operation:** Core trade logging, risk calculation, and charting function 100% offline without requiring internet access.
