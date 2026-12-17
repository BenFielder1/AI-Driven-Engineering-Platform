---
title: Publish and share a pack
parent: Guides
nav_order: 4
---

# Publish and share a pack

Publishing turns the current draft of your pack into an immutable version that other people's apps can use through the [consumer API](integrate-a-workflow.md). This guide covers publishing, the listing, private invites, the marketplace and withdrawing. Build the pack first: [Build a pack](build-a-pack.md).

Marketplace packs are used by **apps**. You can't install another user's pack into an engine project in 1.0.0.

## Publish a version

On the engine project's **Publish** page, an Owner publishes the draft as a version `x.y.z` with release notes.

| Rule | Error |
| --- | --- |
| The version has three numeric parts, no pre-release tags | 400 `VERSION_INVALID` |
| It is greater than every published and withdrawn version | 409 `VERSION_NOT_GREATER` |
| Every pipeline validates, and every secret that tools use has a value (unless it is `consumer`-provided) | 409 `PACK_INVALID` |
| The content differs from the latest published version | 409 `CONFLICT` |

The first publish sets the pack's **slug**, for example `acme-triage`. It never changes after. The slug is 3 to 40 characters of lowercase letters, digits and single hyphens, and it can't be taken or reserved (`sdlc`, `coach`, `careers`, `studio`, `forecasting`, `markets`, `tevrin`, `engine`, `official`, `admin`, `api`, `auth`, `new`): 409 `PACK_SLUG_TAKEN`. Publishing creates the scope `pack:<slug>` that apps request. Once published, a pipeline is addressed as `<slug>.<key>`.

A published version never changes. Moving a canvas node, renaming the pack or changing a secret's value doesn't change its content hash. Changing a prompt does.

## The listing

Each pack has one listing, edited on the Publish page:

| Field | Rule |
| --- | --- |
| Visibility | `public`, or `private` (invite only). The first publish creates it as private |
| Summary | At most 160 characters |
| Description | Markdown, at most 10,000 characters |
| Tags | Up to 5 |
| Status | `listed`, `unlisted` or `withdrawn` |

**Unlisted** hides the pack from browsing and from new access requests (409 `PACK_NOT_LISTED`). Apps that already have access keep it.

You don't write the technical part. The listing page shows, from the latest version: the pipelines, each input's schema, the gates, the scope name, and **the hosts your tools and data sources call**. People see "Sends data to: api.acme.test" before they use the pack.

## Private invites

A private listing is visible only to people you invite, to members of the pack's engine project, and to admins. On the Publish page add up to 200 email addresses. Matching rules:

- The comparison is on the whole address, case-insensitive, after trimming. `raj+dev@acme.test` doesn't match `raj@acme.test`.
- The person's account email must be **verified**. GitHub, GitLab and Bitbucket sign-in verifies it. Otherwise the person confirms a link from **Settings, Profile** (needs SMTP), or an admin marks it verified.
- A listing someone can't see is 404 everywhere, including access requests.
- Removing an address takes effect at once. Their apps lose access to the pack (`ACCESS_REVOKED`).
- A notification email goes out once per address when SMTP is configured, and only once the pack has a slug. Only Owners see the invited addresses.

## The marketplace

**Marketplace** lists the packs a person may see, with search over title, summary and tags, filters (official, public, private-invited, tag) and paging. A pack's page shows the listing, its versions with notes, and **Use in an app**: pick one of your apps, request access, and see the exact token and start-run requests for that app and pack.

Access is granted at once when the person may see the listing and it is `listed`. An app holds at most 50 grants. The five official packs are listed too, published by "Tevrin". An admin can unlist one on an instance, for example `markets` when no Alpaca keys are set.

## Secrets and who pays

A run started through an app uses the **app owner's** LLM connection, never yours. For each pack secret you choose who provides the value:

| `providedBy` | Behaviour |
| --- | --- |
| `publisher` | Your value is used for everyone's runs. You carry that cost and risk |
| `either` | The app's owner may give their own value, confirmed for the hosts it is sent to. If they don't, yours is used |
| `consumer` | The app's owner must give a value. Your value is never used for their runs |

A consumer gives a value on the app's **Access** page. Tevrin sends it only to the hosts the owner saw and confirmed. A new version that sends it to another host needs a new confirmation before it runs for that app. Consumer values are never available through the consumer API.

## See who uses it

The Publish page lists the apps with access: the app name, the owner's display name, the date granted, the state and run counts for the last 30 days per version. It never shows run content, inputs, subjects or secret values.

## Block, withdraw and restore

| Action | Who | Effect |
| --- | --- | --- |
| **Block** an app | An Owner of the pack, or an admin | The app's grant ends and new requests get 403 `ACCESS_BLOCKED`. **Unblock** returns it to `removed`: the app asks again |
| **Withdraw** a version | An Owner or admin | New runs of that version are refused (409 `PACK_VERSION_UNAVAILABLE`). Active runs finish |
| **Withdraw** the pack | An Owner or admin | The pack is hidden and refuses new runs. Every app's access stops (`ACCESS_REVOKED`). Active runs finish |
| **Restore** a pack | Its Owner | The listing is back as `unlisted`. Apps must request access again |

You can't delete an engine project while its listing is `listed` or `unlisted`. Withdraw it first.
