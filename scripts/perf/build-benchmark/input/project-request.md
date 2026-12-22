# Project request

## Summary

Shedshare is a small web app for a neighbourhood tool library. Volunteers lend about 600 tools to about 400 members from one
shed that opens three times a week. Today they use a paper book and a spreadsheet, so nobody knows which tools are out, who is
late, or what is reserved. Shedshare replaces both.

## Who uses it

- **Volunteers** work at the desk. They look up members, lend and take back tools, and record damage.
- **Coordinators** are volunteers who also manage the catalogue and members, waive fees and read the reports.
- **Members** browse the catalogue at home and reserve tools. They sign in with their card number and a PIN.

## What it must do

- Keep a catalogue of tools with a category, a condition, a daily late fee and a maximum loan length.
- Lend a tool in under 20 seconds at the desk, and refuse a loan that breaks the rules, saying which rule.
- Let a member reserve a tool that is out and hold it for them when it comes back.
- Work out late fees the same way every time, and write notices for late tools once a day.
- Give the coordinator three reports, on screen and as CSV.

## Limits

- One shed, one time zone (Europe/London), one language (English).
- No online payments: fees are paid in cash and recorded.
- No emails are sent. Notices are listed for a volunteer to phone or post.
- It runs on one small server with PostgreSQL.
