# Shedshare technical specification

## 1. Overview

Shedshare is the lending system of a neighbourhood tool library: one shed, about 600 tools, 400 members and 40 loans on a busy
Saturday. It has a JSON API, a PostgreSQL database and a React web app with three areas: the public catalogue, the volunteer
desk and the coordinator's reports.

### 1.1 Goals

- A volunteer lends or takes back a tool in under 20 seconds, with the keyboard only.
- The rules for loans, reservations and fees live in one place and give the same answer on every screen.
- The catalogue always shows whether a tool is available now, without a reload longer than one second.
- A coordinator can answer "what is late, what is popular and what do people owe?" without a spreadsheet.

### 1.2 Out of scope

- Online payments, emails and text messages. Notices are shown in a list and marked as sent by hand.
- More than one shed, and moving tools between sheds.
- Photos of tools. The catalogue uses a category icon.
- A native mobile app. The web app works from 360 px wide.

### 1.3 Terms

| Term | Meaning |
| --- | --- |
| Tool | One physical item with its own tag number. Two identical drills are two tools |
| Member | A person who may borrow. Has a card number (`M` and five digits) |
| Volunteer | A member with the role `volunteer`. Works at the desk |
| Coordinator | A member with the role `coordinator`. May do everything a volunteer may |
| Loan | A tool handed to a member, from checkout until return |
| Reservation | A member's place in the queue for a tool |
| Hold | A returned tool kept aside for the first reservation in its queue |
| Open day | A day the shed opens: Wednesday, Saturday and Sunday |

## 2. Functional Requirements

### FR-1 Tool catalogue

The catalogue lists every tool that isn't retired, 24 per page, sorted by name and then by tag. Each row has the tag, name,
category, condition, daily late fee, maximum loan length in days and its availability (`available`, `on_loan`, `on_hold` or
`in_repair`). Anyone may read it without signing in. Only signed-in volunteers see who has a tool.

Acceptance criteria:

- Given 30 tools of which 2 are retired, when a visitor opens the catalogue, then page 1 shows 24 tools, the total is 28 and no
  retired tool appears.
- Given a tool on loan, when a visitor reads it, then the availability is `on_loan` and the borrower isn't in the response.
- Given a tool on loan, when a volunteer reads it, then the response has the borrower's card number and the due date.

### FR-2 Search and filter

The catalogue can be searched by text and filtered by category and availability. Text matches the name, the description and the
tag, ignoring case. Every word must match. The filters combine with "and". An empty search returns everything.

Acceptance criteria:

- Given tools named "Cordless drill" and "Drill press", when a visitor searches "drill cord", then only the first is returned.
- Given a search with a filter for `available`, when a matching tool is on hold, then it isn't returned.
- Given a page beyond the last, when it is requested, then the list is empty, the total is right and the status is 200.

### FR-3 Manage tools

A coordinator adds, edits and retires tools. A tag is `T` and four digits, is unique, and can't be changed after the tool is
created. A tool on loan or on hold can't be retired. Retiring keeps the tool's history. A retired tool can be restored.

Acceptance criteria:

- Given a tag that another tool uses, when a coordinator adds a tool with it, then the answer is 409 `TAG_TAKEN`.
- Given a tool on loan, when a coordinator retires it, then the answer is 409 `TOOL_IN_USE` and nothing changes.
- Given a volunteer who isn't a coordinator, when they add a tool, then the answer is 403 `FORBIDDEN`.

### FR-4 Condition and repair

Every tool has a condition: `good`, `worn` or `broken`. A volunteer may change it at any time, with a note of at most 500
characters. A `broken` tool is `in_repair` and can't be lent. Setting it back to `good` or `worn` makes it available, or puts it
on hold when somebody is waiting.

Acceptance criteria:

- Given an available tool, when a volunteer marks it `broken`, then its availability is `in_repair` and lending it is refused with
  `TOOL_NOT_AVAILABLE`.
- Given a broken tool with a queue, when it is marked `good`, then it goes on hold for the first member in the queue.

### FR-5 Manage members

A volunteer adds and edits members. A member has a name (2 to 80 characters), a phone number, an optional postal address, a role
and a status: `active`, `paused` or `closed`. The card number is given by the system, in sequence, and never reused. Only a
coordinator changes a role or closes a membership. A member with an open loan or unpaid fees can't be closed.

Acceptance criteria:

- Given the last card number is `M00041`, when a volunteer adds a member, then the new card number is `M00042`.
- Given a member with an open loan, when a coordinator closes the membership, then the answer is 409 `MEMBER_HAS_OPEN_ITEMS`.
- Given a volunteer, when they send a different `role`, then the answer is 403 `FORBIDDEN` and no field is saved.

### FR-6 Find a member at the desk

The desk finds a member by card number, by phone number or by part of their name. A full card number returns that member only.
Phone numbers match on their digits, so spaces and `+44` don't matter. Results show the name, card number, status, number of open
loans and fees owed, at most 10 at a time.

Acceptance criteria:

- Given a member with the phone `07700 900123`, when the desk searches `+447700900123`, then that member is found.
- Given 14 members named "Khan", when the desk searches "khan", then 10 are shown with a note that there are more.

### FR-7 Sign in

Members sign in with their card number and a PIN of six digits. A session lasts 12 hours and is kept in an HTTP-only cookie.
After five wrong PINs in 15 minutes a card is locked for 15 minutes. A closed member can't sign in.

Acceptance criteria:

- Given a wrong PIN, when a member signs in, then the answer is 401 `BAD_CREDENTIALS`, whether or not the card exists.
- Given five wrong PINs in 15 minutes, when the right PIN is sent, then the answer is 429 `CARD_LOCKED` with `retryAfterSeconds`.

### FR-8 Lend a tool

A volunteer lends a tool to a member. The system checks every rule of section 6.1 and refuses with every rule that fails, not
only the first. The due date is worked out by section 6.2. Lending a tool on hold for this member completes the reservation.
Two volunteers can't lend one tool at the same time.

Acceptance criteria:

- Given an active member with 2 open loans and an available tool, when the volunteer lends it, then a loan is created with the due
  date of section 6.2 and the tool is `on_loan`.
- Given a member with 5 open loans who also owes 12.00, when a loan is tried, then the answer is 409 `LOAN_REFUSED` and `reasons`
  has `LOAN_LIMIT` and `FEES_OWED`.
- Given two requests for one tool at the same moment, when both are handled, then one succeeds and the other gets 409.

### FR-9 Return a tool

A volunteer takes a tool back, with its condition and an optional note. The loan is closed, the late fee is worked out by section
6.3 and added to the member's account, and the tool becomes available, `on_hold` for the first in the queue, or `in_repair` when it
is broken. A return can be undone for 10 minutes by the volunteer who made it.

Acceptance criteria:

- Given a loan 3 chargeable days late on a tool with a daily fee of 0.50, when it is returned, then a fee of 1.50 is added.
- Given a tool with two people waiting, when it is returned in good condition, then it is on hold for the first and the second stays
  in the queue.
- Given a return made 11 minutes ago, when the volunteer undoes it, then the answer is 409 `UNDO_EXPIRED`.

### FR-10 Renew a loan

A member or a volunteer renews a loan once. The new due date is the old one plus the tool's maximum loan length, moved to an open
day. A loan that is late, already renewed, or on a tool somebody has reserved can't be renewed.

Acceptance criteria:

- Given a loan due on Saturday for a tool with a 7-day limit, when it is renewed, then it is due the next Saturday.
- Given a tool with a waiting reservation, when its loan is renewed, then the answer is 409 `RENEWAL_REFUSED` with the reason
  `RESERVED`.

### FR-11 Reserve a tool

An active member reserves a tool that isn't available. They join the end of its queue. A member can have 3 active reservations and
one per tool. They can't reserve a tool they have on loan. They may cancel at any time.

Acceptance criteria:

- Given an available tool, when a member reserves it, then the answer is 409 `TOOL_AVAILABLE`.
- Given a queue of two, when a third member reserves, then their `position` is 3.
- Given the first in a queue cancels, when the queue is read, then everyone else has moved up by one.

### FR-12 Hold and expire reservations

When a tool goes on hold, the hold lasts until the end of the second open day after today. If it isn't collected, the reservation
expires and the tool goes to the next in the queue, or becomes available. The daily job of FR-14 does this.

Acceptance criteria:

- Given a tool put on hold on a Sunday, when the hold is created, then it lasts until the end of the next Saturday.
- Given a hold that ended yesterday and another member waiting, when the daily job runs, then the first reservation is `expired` and
  the tool is on hold for the second member.

### FR-13 Fees and payments

A member's account lists fees and payments, with the balance owed. A volunteer records a cash payment, never more than is owed. A
coordinator waives a fee with a reason. Fees and payments are never edited or deleted: a mistake is corrected with a new entry.

Acceptance criteria:

- Given a balance of 4.50, when a volunteer records a payment of 5.00, then the answer is 400 `VALIDATION`.
- Given a fee of 3.00, when a coordinator waives it with a reason, then the balance falls by 3.00 and the account shows who waived it.

### FR-14 Daily late notices

Once a day at 06:00 Europe/London, a job finds every late loan and writes a notice: the first when it is 1 day late, the second at 7
days and the third at 21 days. It writes each notice once, however often it runs. Volunteers see the notices that aren't sent yet,
with the member's phone number, and mark them as sent.

Acceptance criteria:

- Given a loan 1 day late, when the job runs twice on that day, then there is one notice of level 1.
- Given the job didn't run for ten days, when it runs, then a loan 8 days late gets one notice of level 2 and none of level 1.
- Given a notice marked as sent, when the list is read, then it isn't shown unless `includeSent=true`.

### FR-15 Reports

A coordinator reads three reports for a range of dates: **late loans** now, **popular tools** (loans per tool, with days on loan) and
**fees** (charged, paid, waived and still owed, per month). A range is at most 366 days. Every report can be downloaded as CSV with
the same rows and order.

Acceptance criteria:

- Given a range of 400 days, when a report is requested, then the answer is 400 `VALIDATION` on `to`.
- Given a member named `=SUM(A1)`, when the late-loan report is downloaded, then the cell starts with an apostrophe.
- Given a volunteer, when they request a report, then the answer is 403 `FORBIDDEN`.

### FR-16 Desk page

The desk page has one input that takes a card number or a tool tag, from a scanner or the keyboard. A card number selects the
member. A tag lends the tool to the selected member, or takes it back when it is on loan. The last 10 actions are listed, each with
an undo while it can be undone. Everything works with the keyboard and is announced to a screen reader.

Acceptance criteria:

- Given a selected member, when the tag of an available tool is entered, then the tool is lent and the focus is back in the input.
- Given a refused loan, when the answer comes back, then every reason is shown in words and read out.
- Given a tag of a tool on loan to anyone, when it is entered, then the page asks for the condition and takes it back.

## 3. Technical Architecture

### 3.1 Stack

| Part | Choice |
| --- | --- |
| Runtime | Node 24, TypeScript 5 (strict), ES modules |
| API | Express 5, Zod 4 for input, `pg` 8 for PostgreSQL. No ORM |
| Web | React 19, React Router 7, Vite 7, plain CSS |
| Tests | Vitest 4, Supertest 7, Testing Library |
| Database | PostgreSQL 18 |

Only these packages are used. No lockfile is written by hand: it is made when a person first installs the packages.

### 3.2 Project layout

```
package.json            scripts and packages for both parts
tsconfig.json           strict settings shared by both parts
server/src/app.ts       createApp(deps): builds the Express app and registers every router
server/src/main.ts      reads the settings, starts the server and, when it is on, the daily job's timer
server/src/migrate.ts   runs the migrations (npm run migrate)
server/src/config.ts    readConfig(env): typed settings, checked at start
server/src/errors.ts    AppError, the error codes and the error middleware
server/src/db.ts        createPool, withTransaction and the Db type
server/src/types.ts     row and domain types shared by the server
server/src/domain/      pure rules: no database, no clock, no Express
server/src/repos/       SQL, one file per table or report
server/src/services/    use cases: a transaction, the rules and the repositories
server/src/routes/      routers: read the input, call a service or repository, shape the answer
server/src/jobs/        the daily job
server/migrations/      numbered SQL files, run in order
server/test/            tests, one file per router or rule file
web/src/api.ts          typed functions for every endpoint
web/src/App.tsx         the routes and the frame
web/src/pages/          one file per page
web/src/components/     shared parts
```

### 3.3 Conventions

- Files are kebab-case, except React components. Named exports only.
- The clock is a function `now(): Date`, passed in `deps`. Nothing in `domain/` or `services/` calls `new Date()` with no argument.
- Money is an integer number of pence everywhere in code and in the database. The API shows it as a string with two decimals.
- Dates without a time are `YYYY-MM-DD` strings in Europe/London. Times are ISO 8601 in UTC.
- SQL always uses parameters. A repository function takes a `Db` as its first argument, so it works inside a transaction.
- A router never holds a rule. A service never reads `req`.
- `createApp` takes `{ db, now, config }`, so tests can pass their own.

### 3.4 Settings

| Name | Default | Meaning |
| --- | --- | --- |
| `PORT` | 3000 | Port of the API |
| `DATABASE_URL` | none, required | PostgreSQL connection |
| `SESSION_HOURS` | 12 | Length of a session |
| `DAILY_JOB_ENABLED` | true | Whether this process runs the daily job |
| `DAILY_JOB_TIME` | 06:00 | When it runs, in Europe/London |

A missing or wrong setting stops the server at start, with the setting's name and never its value.

## 4. Data Models

### 4.1 Database schema

All keys are `bigint generated always as identity`. All times are `timestamptz`. Every table has `created_at`, defaulting to `now()`.

**members**

| Column | Type | Notes |
| --- | --- | --- |
| `card_number` | `text` | Unique. `M` and five digits, from the sequence `member_card_seq` |
| `name` | `text` | 2 to 80 characters |
| `phone` | `text` | As typed |
| `phone_digits` | `text` | Digits only, with `+44` turned into `0`. Indexed |
| `address` | `text` | Null allowed |
| `role` | `text` | `member`, `volunteer`, `coordinator` (check) |
| `status` | `text` | `active`, `paused`, `closed` (check) |
| `pin_hash` | `text` | scrypt, with its salt |

**tools**

| Column | Type | Notes |
| --- | --- | --- |
| `tag` | `text` | Unique. `T` and four digits |
| `name` | `text` | 2 to 120 characters |
| `description` | `text` | At most 2,000 characters, default empty |
| `category` | `text` | `power`, `hand`, `garden`, `ladder`, `cleaning`, `other` (check) |
| `condition` | `text` | `good`, `worn`, `broken` (check) |
| `condition_note` | `text` | Null allowed, at most 500 characters |
| `daily_fee_pence` | `integer` | 0 to 2,000 |
| `max_loan_days` | `integer` | 1 to 28 |
| `retired_at` | `timestamptz` | Null while in use |

**loans**

| Column | Type | Notes |
| --- | --- | --- |
| `tool_id`, `member_id` | `bigint` | Foreign keys |
| `lent_by`, `returned_to` | `bigint` | Members. `returned_to` is null while open |
| `lent_on`, `due_on` | `date` | Europe/London dates |
| `renewed_at` | `timestamptz` | Null until renewed |
| `returned_at` | `timestamptz` | Null while open |

A unique partial index on `tool_id` where `returned_at is null` makes a second open loan impossible.

**reservations**

| Column | Type | Notes |
| --- | --- | --- |
| `tool_id`, `member_id` | `bigint` | Foreign keys |
| `status` | `text` | `waiting`, `on_hold`, `completed`, `cancelled`, `expired` (check) |
| `hold_until` | `date` | Set only while `on_hold` |
| `closed_at` | `timestamptz` | Set when completed, cancelled or expired |

A unique partial index on (`tool_id`, `member_id`) where the status is `waiting` or `on_hold`. Another on `tool_id` where it is
`on_hold`. The queue order is `created_at`, then the key.

**account_entries**

| Column | Type | Notes |
| --- | --- | --- |
| `member_id` | `bigint` | Foreign key |
| `loan_id` | `bigint` | Null for a payment |
| `kind` | `text` | `fee`, `payment`, `waiver`, `reversal` (check) |
| `amount_pence` | `integer` | Positive for a fee, negative for the others |
| `reason` | `text` | Required for a waiver |
| `made_by` | `bigint` | The volunteer. Null for the daily job |

The balance is the sum of `amount_pence`. Rows are never updated or deleted.

**sessions** has `token_hash` (unique, SHA-256), `member_id` and `expires_at`. **sign_in_attempts** has `card_number` and `failed_at`.

### 4.2 Notices table

Added by the second migration.

| Column | Type | Notes |
| --- | --- | --- |
| `loan_id` | `bigint` | Foreign key |
| `level` | `integer` | 1, 2 or 3 (check) |
| `days_late` | `integer` | When it was written |
| `sent_at`, `sent_by` | `timestamptz`, `bigint` | Null until marked as sent |

Unique on (`loan_id`, `level`).

### 4.3 Availability

A tool's availability is never stored. It is worked out in SQL, in this order: `in_repair` when the condition is `broken`, `on_loan`
when it has an open loan, `on_hold` when it has a reservation `on_hold`, else `available`.

## 5. API Contracts

### 5.1 General rules

- Every path starts with `/api`. Bodies are JSON. Names are camelCase.
- Lists answer `{ "items": [...], "page": 1, "pageSize": 24, "total": 28 }`. `page` starts at 1. `pageSize` is 1 to 100.
- A wrong or unknown field is 400 `VALIDATION`, with `fields`: a message for each field name.
- Not signed in is 401 `SIGN_IN_REQUIRED`. The wrong role is 403 `FORBIDDEN`. A missing row is 404 `NOT_FOUND`.
- A change made with a cookie needs the header `X-Requested-With: shedshare`, else 403 `BAD_ORIGIN`.

### 5.2 Errors

```json
{ "error": { "code": "LOAN_REFUSED", "message": "This loan isn't allowed.", "reasons": ["LOAN_LIMIT", "FEES_OWED"] } }
```

| Code | Status | When |
| --- | --- | --- |
| `VALIDATION` | 400 | The input is wrong. Has `fields` |
| `SIGN_IN_REQUIRED` | 401 | No session, or it has ended |
| `BAD_CREDENTIALS` | 401 | Wrong card number or PIN |
| `FORBIDDEN`, `BAD_ORIGIN` | 403 | Wrong role, or the header is missing |
| `NOT_FOUND` | 404 | No such row |
| `TAG_TAKEN`, `TOOL_IN_USE`, `TOOL_AVAILABLE`, `TOOL_NOT_AVAILABLE` | 409 | FR-3, FR-4, FR-11 |
| `MEMBER_HAS_OPEN_ITEMS` | 409 | FR-5 |
| `LOAN_REFUSED`, `RENEWAL_REFUSED`, `RESERVATION_REFUSED` | 409 | A rule failed. Has `reasons` |
| `UNDO_EXPIRED` | 409 | FR-9 |
| `CARD_LOCKED` | 429 | FR-7. Has `retryAfterSeconds` |
| `INTERNAL` | 500 | Anything else. The message never has details |

### 5.3 Tools API

| Method and path | Role | Body or query | Answer |
| --- | --- | --- | --- |
| GET `/api/tools` | anyone | `q`, `category`, `availability`, `page`, `pageSize` | A page of tools |
| GET `/api/tools/:tag` | anyone | | A tool |
| POST `/api/tools` | coordinator | `tag`, `name`, `description?`, `category`, `dailyFee`, `maxLoanDays` | 201 and the tool |
| PATCH `/api/tools/:tag` | coordinator | Any of the above but `tag` | The tool |
| POST `/api/tools/:tag/condition` | volunteer | `condition`, `note?` | The tool |
| POST `/api/tools/:tag/retire`, `/restore` | coordinator | | The tool |

A tool is `{ tag, name, description, category, condition, dailyFee: "0.50", maxLoanDays, availability, queueLength }`. For a volunteer
it also has `conditionNote` and, on loan, `loan: { id, cardNumber, memberName, dueOn, daysLate }`.

### 5.4 Members API

| Method and path | Role | Body or query | Answer |
| --- | --- | --- | --- |
| POST `/api/session` | anyone | `cardNumber`, `pin` | The signed-in member. Sets the cookie |
| DELETE `/api/session` | signed in | | 204 |
| GET `/api/me` | signed in | | Me, my open loans, reservations and balance |
| GET `/api/members` | volunteer | `q` (2 or more characters) | `{ items, more }`, at most 10 |
| GET `/api/members/:card` | volunteer | | A member with loans, reservations and account |
| POST `/api/members` | volunteer | `name`, `phone`, `address?`, `pin` | 201 and the member |
| PATCH `/api/members/:card` | volunteer | `name?`, `phone?`, `address?`, `status?`, `role?` | The member |
| POST `/api/members/:card/payments` | volunteer | `amount` | 201 and the account |
| POST `/api/members/:card/waivers` | coordinator | `entryId`, `reason` | 201 and the account |

A member is `{ cardNumber, name, phone, address, role, status, openLoans, owed: "0.00" }`. A PIN or its hash is never in an answer.

### 5.5 Loans API

| Method and path | Role | Body | Answer |
| --- | --- | --- | --- |
| POST `/api/loans` | volunteer | `tag`, `cardNumber` | 201 and the loan |
| POST `/api/loans/:id/return` | volunteer | `condition`, `note?` | `{ loan, fee: "1.50", tool, holdFor }` |
| POST `/api/loans/:id/undo-return` | volunteer | | The loan, open again |
| POST `/api/loans/:id/renew` | the borrower or a volunteer | | The loan |

A loan is `{ id, tag, toolName, cardNumber, memberName, lentOn, dueOn, renewed, returnedAt, daysLate }`. `holdFor` is `null` or
`{ cardNumber, name, phone, until }`.

Undoing a return opens the loan again, adds a `reversal` for the fee, and puts back a reservation that was moved to `on_hold`. It is
refused with `UNDO_EXPIRED` when the tool has been lent since.

### 5.6 Reservations API

| Method and path | Role | Body | Answer |
| --- | --- | --- | --- |
| POST `/api/reservations` | signed in | `tag`, `cardNumber?` (volunteers only) | 201 and the reservation |
| DELETE `/api/reservations/:id` | its member or a volunteer | | 204 |
| GET `/api/tools/:tag/queue` | volunteer | | The queue, in order |

A reservation is `{ id, tag, toolName, status, position, holdUntil }`. `position` is `null` unless it is `waiting` or `on_hold`.

### 5.7 Notices API

| Method and path | Role | Query | Answer |
| --- | --- | --- | --- |
| GET `/api/notices` | volunteer | `includeSent`, `page`, `pageSize` | A page of notices |
| POST `/api/notices/:id/sent` | volunteer | | The notice |

A notice is `{ id, level, daysLate, createdAt, sentAt, loan: { id, tag, toolName, dueOn }, member: { cardNumber, name, phone } }`.

### 5.8 Reports API

| Method and path | Role | Query | Answer |
| --- | --- | --- | --- |
| GET `/api/reports/late` | coordinator | | Rows of late loans, the latest first |
| GET `/api/reports/popular` | coordinator | `from`, `to` | Rows of tools, most loans first, then tag |
| GET `/api/reports/fees` | coordinator | `from`, `to` | One row a month, oldest first |

With `Accept: text/csv` or `?format=csv` the answer is CSV: UTF-8 with a byte-order mark, a header row, `\r\n` line ends, and quotes
round any value with a comma, a quote or a line break. A value that starts with `=`, `+`, `-` or `@` gets an apostrophe in front,
unless it is a number. The file name has the report and its dates.

- **late:** `tag`, `toolName`, `cardNumber`, `memberName`, `phone`, `dueOn`, `daysLate`, `feeSoFar`.
- **popular:** `tag`, `toolName`, `category`, `loans`, `daysOnLoan`. A loan counts when it was lent in the range.
- **fees:** `month` (`2026-04`), `charged`, `paid`, `waived`, `owedAtEnd`. A month with nothing is a row of zeros.

## 6. Feature Specifications

### 6.1 Loan rules

A loan is refused with every reason that applies, in this order:

| Reason | When |
| --- | --- |
| `MEMBER_NOT_ACTIVE` | The member's status isn't `active` |
| `LOAN_LIMIT` | The member has 5 open loans |
| `LATE_LOAN` | The member has a loan that is late |
| `FEES_OWED` | The member owes 10.00 or more |
| `TOOL_RETIRED` | The tool is retired |
| `TOOL_IN_REPAIR` | The tool's condition is `broken` |
| `TOOL_ON_LOAN` | The tool has an open loan |
| `TOOL_ON_HOLD` | The tool is on hold for somebody else |

The rules are one pure function, `checkLoan(facts): LoanReason[]`. The desk and the tests use nothing else.

**Example.** A paused member with 5 loans asks for a broken tool: `MEMBER_NOT_ACTIVE`, `LOAN_LIMIT`, `TOOL_IN_REPAIR`.

A renewal is refused with `ALREADY_RENEWED`, `LATE`, `RETURNED` or `RESERVED`. A reservation is refused with `MEMBER_NOT_ACTIVE`,
`RESERVATION_LIMIT` (3), `ALREADY_RESERVED`, `HAS_ON_LOAN` or `TOOL_RETIRED`.

### 6.2 Due dates

The due date is `lentOn` plus the tool's maximum loan days, moved forward to the next open day when it isn't one. Open days are
Wednesday, Saturday and Sunday. Closed periods (such as Christmas) aren't modelled.

| Lent on | Maximum days | Plus days | Due on |
| --- | --- | --- | --- |
| Saturday 4 April 2026 | 7 | Saturday 11 April | Saturday 11 April |
| Sunday 5 April 2026 | 5 | Friday 10 April | Saturday 11 April |
| Wednesday 1 April 2026 | 1 | Thursday 2 April | Saturday 4 April |

A hold ends on the second open day after the day it starts: from a Sunday, Wednesday is the first and Saturday the second.

### 6.3 Late fees

A loan is late from the day after its due date. Days late are calendar days. **Chargeable days** are the open days after the due date,
up to and including the day of return. The fee is chargeable days × the daily fee, at most 20 × the daily fee, and never more than
30.00.

**Example.** Due Saturday 11 April, returned Sunday 19 April, daily fee 0.50. Days late: 8. Open days after the due date: Sunday 12,
Wednesday 15, Saturday 18, Sunday 19. That is 4 chargeable days, so the fee is 2.00.

While a loan is open, `feeSoFar` in the late report is the fee if it came back today.

### 6.4 Queue and holds

`placeNext(tool)` is the only code that moves a queue. It runs in the transaction that made the tool free: a return, a repair, a
cancelled hold, an expired hold. It takes the first `waiting` reservation whose member is `active`, sets it `on_hold` with the hold
date of section 6.2, and returns it, or `null`. A member who isn't active is passed over and keeps their place.

A lock on the tool's row (`select ... for update`) comes first in every transaction that lends, returns, reserves or places a hold, so
two of them can't run together for one tool.

### 6.5 Daily job

The job runs in this order, each part in its own transaction:

1. Expire holds whose `hold_until` is before today, and call `placeNext` for each tool.
2. Write notices. A loan gets the highest level it has reached and hasn't been given: 1 from day 1, 2 from day 7, 3 from day 21. Lower
   levels that were missed aren't written.
3. Delete ended sessions and sign-in attempts older than a day.

One failed loan or hold is logged and doesn't stop the others. An advisory lock (`pg_try_advisory_lock`) keeps two processes from
running it together: the second does nothing. `runDailyJob({ db, now })` returns `{ expired, held, notices }` and can be called by a
test. A timer checks each minute whether today's run is due.

## 7. Design System & UI/UX

### 7.1 Look and components

- System font, 16 px base, 1.5 line height. Spacing in steps of 4 px. One accent colour, `#1f6f4a`, with white text (contrast 6.1).
- Light only. Colours are CSS variables in `web/src/styles.css`. No colour is written in a component.
- Shared parts: `Button`, `Field` (label, hint, error), `Badge`, `Table`, `Pager`, `Notice` (for messages) and `Dialog`.
- `Badge` shows availability in words and colour: green available, amber on hold, grey on loan, red in repair.
- Every list has a loading, an empty and an error state. An error has a "Try again" button.

### 7.2 Catalogue pages

`/` is the catalogue: a search box, two selects for category and availability, a grid of cards (1 column below 600 px, 3 above) and a
pager. The filters are in the address, so a link keeps them. Typing waits 300 ms before it searches.

`/tools/:tag` is one tool: its details, availability, the length of the queue, and "Reserve" for a signed-in member when it isn't
available. A coordinator also sees "Edit" and "Retire". `/sign-in` has the card number and the PIN. `/me` shows my loans with "Renew",
my reservations with "Cancel" and my balance.

### 7.3 Desk pages

`/desk` follows FR-16. On the left is the input and the selected member with their status, loans and balance. On the right are the last
10 actions. Refusals use these words:

| Reason | Words |
| --- | --- |
| `MEMBER_NOT_ACTIVE` | This membership isn't active. |
| `LOAN_LIMIT` | They already have 5 tools. |
| `LATE_LOAN` | They have a tool that is late. |
| `FEES_OWED` | They owe 10.00 or more. |
| `TOOL_RETIRED` | This tool is retired. |
| `TOOL_IN_REPAIR` | This tool is being repaired. |
| `TOOL_ON_LOAN` | This tool is already out. |
| `TOOL_ON_HOLD` | This tool is kept for someone else. |

`/desk/members/:card` shows a member with their loans, reservations and account, and has "Take payment", "Edit" and, for a coordinator,
"Waive". `/desk/notices` lists the notices to send, with "Mark as sent".

### 7.4 Reports page

`/reports` has a tab for each report, two date inputs (the last 30 days by default) and "Download CSV". The tables scroll sideways on a
narrow screen and keep their first column in view. Totals are in the last row of the fees report.

### 7.5 Accessibility

WCAG 2.2 AA. Every control has a visible label and a visible focus. Results of an action are announced in one `aria-live="polite"`
region; refusals use `role="alert"`. A dialog keeps the focus inside and gives it back. Tables have a caption and column headers.
Nothing depends on colour alone.

## 8. Security & Authentication

### 8.1 Sessions and roles

- The cookie `shedshare_session` is HTTP-only, `SameSite=Lax`, and `Secure` outside development. It holds 32 random bytes. Only their
  hash is stored.
- PINs are hashed with scrypt and a random salt, and compared in constant time. A card that doesn't exist costs the same time.
- `requireRole('volunteer')` and `requireRole('coordinator')` are the only role checks. A coordinator passes both.
- Closing or pausing a member ends their sessions.

### 8.2 Input and output

- Every body and query is read with a strict Zod schema. Bodies are at most 100 KB.
- Error answers never have SQL, a stack or a path. The server log has the request id, never a PIN, a cookie or an address.
- The headers `Content-Security-Policy`, `X-Content-Type-Options`, `Referrer-Policy` and `X-Frame-Options: DENY` are on every answer.

## 9. Testing Strategy

- **Rules:** every reason, every row of the due-date table and the fee example have a unit test. No mocks.
- **API:** Supertest against `createApp` with a real database named in `TEST_DATABASE_URL`. Each file makes its own schema and drops it.
  Tests are skipped, with a message, when it isn't set.
- **Each endpoint:** success, wrong input, not signed in, wrong role, and each error code it can give.
- **Races:** two loans of one tool at the same moment, and two returns.
- **Web:** Testing Library with a fake `fetch`. The desk page has a test for each acceptance criterion of FR-16.
- **Clock:** tests pass a fixed `now`.

## 10. Deployment & Infrastructure

One process serves the API and the built web app from `web/dist`. `npm run migrate` runs the files of `server/migrations` that
`schema_migrations` doesn't list, each in a transaction. `GET /api/health` answers 200 `{ "status": "ok" }` when the database answers
within a second, else 503. Logs are one JSON object a line.

## 11. Open Questions

- Should a member see how long the queue is likely to take? Not in this version.
- Should the shed's closed periods move due dates? Not in this version (section 6.2).
