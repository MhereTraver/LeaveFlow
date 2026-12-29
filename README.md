# LeaveFlow — Modern Zero-Budget Annual Leave Management System

A complete, self-hosted, enterprise-grade annual leave management web application built to replace legacy systems and manual spreadsheets — with **$0 licensing and $0 database hosting cost**.

## Architecture (Zero Monthly Cost)
- **Backend:** ASP.NET Core 10 Minimal API (`net10.0`) with JWT + HttpOnly Cookie auth & Role-Based Access Control (`Employee`, `Manager`, `HRAdmin`).
- **Database:** Embedded single-file **SQLite** (`App_Data/leaveflow.db`) — auto-created and seeded on first startup. Back up by downloading a single file.
- **Frontend:** Modern responsive SPA (`wwwroot/`) with pure CSS design tokens, light/dark mode, and inline SVG icons/charts — **zero Node.js build step, zero paid libraries, zero external CDN dependencies** (works offline on company LAN too).

## Quick Start (Windows)
Double-click **`start.bat`** or run:
```powershell
dotnet run --launch-profile LeaveFlow
```
Then open **http://localhost:5080**.

## Demo Accounts (Password: `Password123!`)
| Role | Email | User |
| :--- | :--- | :--- |
| **Employee** | `employee@leaveflow.local` | Lerato Dlamini (Engineering) |
| **Manager** | `manager@leaveflow.local` | Thabo Mokoena (Engineering Manager) |
| **HR Admin** | `admin@leaveflow.local` | Naledi Khumalo (Head of People & HR) |

> Change or deactivate demo accounts in **HR Administration → Employees** before going live.

## Complete Features
- **Authentication & Security:** PBKDF2-SHA256 salted password hashing (100k iterations), JWT auth, RBAC, self-registration toggle, password reset, strict authorization checks (prevents self-approval & double-approval race conditions).
- **Employee Self-Service:** Balance cards per leave type, immutable **Balance Ledger**, smart Leave Request modal with **live working-day calculation** (auto-skips weekends & public holidays), half-day AM/PM support, own/team overlap conflict warnings, blackout period detection, handover colleague notes, supporting document upload (medical notes, PDF/image up to 5 MB), draft saving, and withdrawal/cancellation with automatic balance restoration.
- **Manager Approval Workflow:** Dedicated Pending/Approved/Rejected queue, inline Approve/Reject, **Bulk Approve**, **Team Overlap Warnings**, projected balance view, **Approval Delegation** (for out-of-office managers), and in-app notification bell.
- **Interactive Calendar & Team Planner:** Month Grid calendar + **Team Gantt Timeline** matrix showing coverage risk footer, department/personal filters, public holidays, click-to-request dates, and **`.ICS` Calendar Export** (Outlook / Google Calendar / Apple Calendar).
- **HR Administration:** Employee directory CRUD + **Bulk CSV Import** (migrate from legacy Excel!), Departments with min coverage %, configurable Leave Policies/Types (paid/unpaid, carry-over cap, attachment rules, half-day rules), manual Balance Adjustments (audited), **Year-End Carry-Over Engine** with dry-run preview, Public Holidays with **ZA / US / UK / Generic presets**, Blackout/Freeze Periods, immutable **Audit Log**, Company Settings, and **1-Click SQLite Database Backup**.
- **Reports & Analytics:** Monthly trend bar chart, leave-type donut chart, department utilization chart, Annual Leave Balance Liability table, **CSV exports** (Requests, Balances, Audit Log), and print-friendly **PDF reporting** (`Ctrl+P` / Print button).

## Zero-Budget Deployment Options
1. **Company LAN / Office PC (Free):** Run `start.bat` on an always-on PC or server; staff access `http://<SERVER-IP>:5080`.
2. **Docker / Oracle Cloud Always Free VM (Free):**
   ```bash
   docker compose up -d --build
   ```
   Set a strong `LEAVEFLOW_JWT_KEY` environment variable (32+ random characters).
3. **Render / Fly.io / Railway Free Tier:** Deploy directly using the included `Dockerfile` and mount a persistent volume to `/app/App_Data`.

## Backups
Go to **HR Administration → Settings & Backup → Download Database (.db)** anytime, or copy `App_Data/leaveflow.db` and `App_Data/uploads/`.
