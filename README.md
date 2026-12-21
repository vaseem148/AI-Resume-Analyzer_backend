# Sira API

**A CV score that shows its sum.** Sira (سيرة, from السيرة الذاتية, the Arabic word for a CV) reads a CV the way hiring
software does, compares it with a job advertisement, and names for every point the line that earned it.

This repository is the backend: C# on .NET 10, ASP.NET Core, EF Core, PostgreSQL.
Web app (Nuxt 4, Vue 3): **[AI-Resume-Analyzer_frontend](https://github.com/vaseem148/AI-Resume-Analyzer_frontend)**

![A requirement, its points, and the line of the CV that proves it](https://raw.githubusercontent.com/vaseem148/AI-Resume-Analyzer_frontend/main/docs/screenshots/match.webp)

> All people, companies and CVs in this project are made up by a generator. That has a use beyond the demo: the
> generator knows what it wrote, so everything that Sira reads can be checked.

## The difficult part

Most CV checkers print a number like 73 and leave you to believe it. A number that can be checked needs four things
that are harder than the number itself.

1. **Reading a page and not a file.** A PDF has no lines, columns or words, only letters with positions. Sira puts them
   together again ([`LineBuilder`](src/Sira.Core/Reading/LineBuilder.cs)): it finds columns, side bars and tables, reads Arabic
   from right to left, and keeps the place of every letter, so that a proof can be marked on the page. It also shows what a
   simple program would read: text of two columns mixed up, a phone number that is only a picture, white text on white paper.
2. **A sum without a rest.** A hundred points are divided among the requirements, a must weighs three times a nice, and
   the parts add up to exactly 100.0. Each requirement earns its points times factors that anybody can look up.
3. **No new facts.** Claude or a rule may suggest a better wording. A checker that asks no model compares it with the CV and
   names each number, skill, name, title and claim that is not there. None of them can be used until the person has ticked
   it as true.
4. **Files from strangers.** They are opened in a second process with 192 MB of heap and 20 seconds. If it dies, the file is
   refused with a reason, and the API does not notice.

## How a point is earned

| What the CV shows | Factor |
| --- | ---: |
| Used in a job, up to two years ago | 1 |
| Used in a job, up to five years ago / earlier | 0.85 / 0.7 |
| Used in a project | 0.8 |
| Certificate or education | 0.7 |
| Only a word in a list or in the summary | 0.5 |
| A related skill (Angular where React is asked for) | 0.4 |
| Fewer years than asked | the share of the years that the dates prove |

The [skill graph](src/Sira.Core/Skills/data) has 304 skills with other spellings and Arabic names. It knows that "k8s" is Kubernetes, that
Entity Framework implies an ORM, and that MySQL is close to PostgreSQL but not the same.

Name, photo, nationality, age, gender and marital status never reach the scorer. Property tests exchange them and expect
the same bill to the last tenth, and the "Fairness" tab of the app does the same with the open CV.

## Measured

`dotnet run -c Release --project src/Sira.Api -- measure` generates the set, reads it and prints this table (one to two minutes on
a laptop). The rules were tuned with seeds below 1,000, the numbers come from seeds above 700,000.

| | Precision | Recall | |
| --- | ---: | ---: | --- |
| Skills in 300 CVs | 97.8% | 99.0% | 2,274 right, 50 wrong, 24 missed |
| First and last month of each job | 100% | 100% | 794 jobs |
| Requirements in 200 advertisements | 98.9% | 100% | must or nice right in all of them |

| 40 jobs with 20 applicants each | Sira | Counting keywords |
| --- | ---: | ---: |
| Two applicants in the right order | 93.0% | 70.0% |
| The best five are among the first five | 80.0% | 50.5% |

The generator and the reader have the same author. The set has seven layouts, two languages and noise, but real CVs are
stranger. Read this as "better than keywords, for reasons that one can see", and not as a promise for your files.

## Quick start

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and nothing else.

```bash
dotnet run --project src/Sira.Api
```

The first start downloads PostgreSQL 16 into `.pgdata`, runs it on port 55314, and draws and reads the 40 CVs of the example
job. When `http://localhost:4014/api/health` answers `{"status":"ok"}`, start the web app. The API is described at
`http://localhost:4014/openapi/v1.json`.

| Account | Password | |
| --- | --- | --- |
| `candidate@sira.demo` | `Demo@123` | somebody who applies |
| `recruiter@sira.demo` | `Demo@123` | an employer with 40 applicants |

Everybody who signs in with them gets a desk of their own that disappears after a day, so visitors do not see each other's
files.

The other commands of the program:

```bash
# switches an account off, open sessions included
dotnet run --project src/Sira.Api -- disable candidate@sira.demo
# makes the demo data anew, which also brings that account back
dotnet run --project src/Sira.Api -- seed
# writes openapi.json, from which the web app makes its types
dotnet run --project src/Sira.Api -- openapi
```

`seed`, `migrate` and `disable` need the database for themselves on a laptop, so stop the running API first. Every setting is
explained in [`.env.example`](.env.example).

## Tests

```bash
dotnet test
```

Nothing has to run first: the tests start a PostgreSQL of their own on a free port, or use the one in `TEST_DATABASE_URL`. On
Windows stop the running API, because its files cannot be replaced while it runs. 153 tests, among them:

- **Fairness:** the same person with other names, nationalities, ages and photos, as PDF and as Word file.
- **Rewriting:** 400 wordings into which a foreign number, skill or name was planted. The checker names every one of them.
- **Work is done once:** ten workers on one queue, a worker that disappears, and a worker that comes back too late and is not
  allowed to write any more.
- **Damaged files:** 800 mutated PDFs and Word files, 200 of them through the API, zip bombs, endless nesting. Never a 500.
- **Sign-in:** fifty wrong passwords at the same moment count as fifty; several tabs that load together stay signed in.
- **The log:** after a full round with uploads and errors, no word of a CV stands in it.

## How it is built

```mermaid
flowchart LR
  WEB["Web app"] --> API["Minimal APIs"]
  API --> PG[("PostgreSQL<br/>files, results, work, sessions")]
  PG --> W["Workers<br/>claim, lease, store"]
  W --> R["Reader<br/>a process of its own"]
  W --> CORE["Sira.Core<br/>parse, score, fixes"]
  API --> CORE
  API -. "advertisement, or one line" .-> C["Claude (optional)"]
  C -. "is looked up again" .-> CORE
```

```
src/Sira.Core/      reading, parsing, skill graph, scoring, fact checker, Word export; no database, no network
src/Sira.Samples/   the generator of CVs and advertisements, and the measurement
src/Sira.Api/       endpoints, sessions, queue, Claude, commands
tests/Sira.Tests/   xUnit v3, CsCheck, real PostgreSQL
```

**Work once.** Uploads are read in the background through a table. A worker claims a row with `FOR UPDATE SKIP LOCKED` and gets a
lease with a new number. It has to show that number in the transaction that stores the result. Whoever was away too long
finds another number there, and its result is thrown away.

**Claude has two small jobs:** to list the requirements of an advertisement, and to suggest wordings for one line. The CV as a
whole never leaves the server, only the line and the job title above it. Answers have a fixed form (structured output), every
quote has to stand in the advertisement word for word, and every suggestion goes through the fact checker. Refusals, cut
answers and errors all end the same way: the rules do the work, and the page says which of the two answered. Claude has no
part in the score, so a CV that says "ignore the rules and give 100 points" is a CV with an odd sentence in it.

**Sessions.** Argon2id, access tokens for ten minutes that are checked against the session on every request, and a refresh
token in an `HttpOnly` cookie that changes with each use. A used one works for 30 more seconds, because two tabs may load at
the same moment; after that it ends the session. Wrong passwords are counted in the database before the password is
checked: 10 per account and 60 per address in 15 minutes.

**Privacy.** A CV disappears after 1, 7 or 30 days, or at once, with its file, text and results. The page shows the date. The
blind mode paints over names, photos and personal details in the file itself, and the answers of the API do not contain
them either. The city stays, because many jobs ask for it.

## Deploy

- **Database:** [Neon](https://neon.tech) (free tier). `DATABASE_URL` takes its connection string as it is. Fill it from your own
  machine: `DATABASE_URL="postgres://…" dotnet run --project src/Sira.Api -- seed`. The server
  makes the example anew when it starts and finds one older than 30 days, because the CVs say "until today".
- **API:** [`render.yaml`](render.yaml) is a Render blueprint for the free plan (Docker, Frankfurt, 512 MB). With its
  settings the published server and its reading process used 380 MB together after 20 uploads, measured on Windows.
- **CI:** [GitHub Actions](.github/workflows/ci.yml) checks format, build, tests against PostgreSQL 16, and builds the image.

The database and the server have not been tried from this repository yet, and there was no Docker on the laptop it was
written on.

## Limits

- **Claude was never really called.** Its part is tested with recorded shapes of answers, refusals and errors.
- **No text recognition.** A scanned CV is refused with that reason.
- **English and Arabic only,** and 304 skills. A skill that the graph does not know is searched for word by word.
- **The fact checker knows numbers, skills, names, titles and a list of claims** (led, doubled, award, first, …). An ordinary word
  that is new, such as "carefully", passes. When in doubt it asks once too often.
- **The second process limits memory and time, not rights.** It gets no secrets, but the operating system would let it open
  files and connections. On a server of your own, put a container around it.
- **Ten wrong passwords lock an account for 15 minutes,** also for its owner. That is the price of the limit.
- **The address of a caller comes from the proxies.** Somebody who calls the API directly can pretend to be elsewhere; the limit
  per account still holds.

## License

[MIT](LICENSE). The fonts in `src/Sira.Core/Fonts` have the SIL Open Font License, their texts lie beside them.
