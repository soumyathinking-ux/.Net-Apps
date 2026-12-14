# KPI definitions

Every number in the report follows the rules below, so two people running the same file get the same answer. The same text appears on the report's "Definitions and settings" page and as tooltips on the dashboard tiles.

## The reporting period

- The period runs from the **From** date (00:00) to the end of the **To** date. Both are inclusive.
- With no dates set, the period starts on the day of the earliest *opened* time and ends on the day of the latest date anywhere in the file.
- "Opened in the period" uses the opened time. "Resolved in the period" uses the resolved time, or the closed time when a ticket has no resolved time.

## Volume

| Measure | Definition |
|---|---|
| Incidents opened | Tickets opened in the period, cancelled ones included (the tile shows how many were cancelled). |
| Incidents resolved | Tickets resolved in the period, cancelled ones excluded. Includes tickets opened before the period. |
| Open backlog | Tickets open at the end of the period: opened before it ends, not cancelled, not resolved by then. |
| Backlog change | Backlog at the end minus backlog at the start. |

Status is read from the status column when there is one. Without one, a ticket with a resolved or closed time counts as resolved. A ticket whose status says it is still open but which has a resolved time is treated as open, and the data quality page says so.

## Time to resolve (MTTR)

- Elapsed calendar time from opened to resolved, for tickets resolved in the period.
- The **median** is the headline figure, because a few very old tickets pull the mean up. The mean and the 90th percentile are shown beside it.
- Percentiles use the same method as Excel's `PERCENTILE.INC`.

## SLA

Each priority has a response target and a resolution target, in hours, and a clock:

- **24x7**: every hour counts (defaults: P1 and P2).
- **Business hours**: only working hours count, 09:00 to 17:00 Monday to Friday by default, minus any public holidays you enter (defaults: P3 to P5).

| Priority | Response | Resolution | Clock |
|---|---|---|---|
| P1 - Critical | 15 min | 4 h | 24x7 |
| P2 - High | 30 min | 8 h | 24x7 |
| P3 - Moderate | 2 h | 24 h | Business hours |
| P4 - Low | 8 h | 40 h | Business hours |
| P5 - Planning | 16 h | 80 h | Business hours |

These are common starting points, not a standard. Change them on the Settings screen to match your own service levels.

| Measure | Definition |
|---|---|
| Resolution SLA met | Of tickets resolved in the period, the share whose time to resolve on the SLA clock was within target. Tickets with an unknown priority are left out. |
| Response SLA met | Of tickets opened in the period (not cancelled), the share whose first response came within target. A resolution counts as a response if no response was recorded. A ticket with neither that is still inside its target at the end of the period is left out until it responds or breaches. Only shown when the file has a first-response column. |
| Open past target | Open tickets at the end of the period that have already used up their resolution target. |
| SLA from the file | Optional. Uses the file's own met/breached flag for resolution SLA instead of calculating it. A column called "breached" is inverted automatically, and you can override that on the mapping screen. |

## Quality of service

| Measure | Definition |
|---|---|
| Reopen rate | Of tickets resolved in the period that have a reopen count, the share reopened at least once. |
| Fixed without reassignment | Of tickets resolved in the period that have a reassignment count, the share with a count of 0. Often used as a stand-in for first-time fix. |

## Status colours

Every status is shown as a colour, an icon and words, so it never depends on colour alone.

| Measure | On target | Watch | Off target |
|---|---|---|---|
| Resolution and response SLA | at or above the SLA target (default 90%) | up to 5 points below | more than 5 points below |
| Open backlog | shrank or held steady | grew by up to 10% | grew by more than 10% |
| Reopen rate | 5% or less | up to 10% | above 10% |
| Fixed without reassignment | 70% or more | 50% or more | below 50% |

## Trend

The trend charts group by day for periods up to 31 days, by week (starting Monday) up to 182 days, and by month beyond that. You can force one on the Settings screen.

## Backlog age

Open tickets at the end of the period are grouped by how long they have been open: under 1 day, 1 to 3 days, 3 to 7 days, 7 to 30 days and over 30 days.

## Data quality

Rows are skipped, and counted on the data quality page, when they have no ticket ID, no readable opened time, or an ID already seen earlier in the file. Rows with an unknown priority, an unreadable date, or a resolved time before the opened time are kept, with the problem value ignored, and listed as warnings with example row numbers. Row numbers count the header as row 1, so they match what you see in Excel.
