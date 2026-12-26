# Phase 88: AI providers and translation

Each organization decides whether its messages may be translated with AI, by which provider, and how much. It is the
first phase of Release 5, and later AI functions use the same provider layer. See
[ADR-052](../ADR.md#adr-052-ai-providers-per-organization) for the decisions.

> **Not yet used with a real AI account.** Both interfaces are tested against simulations written from the providers'
> documentation. The checks to make with real accounts are at the end of this page.

## Important when upgrading

**AI is now off for organizations until an owner switches it on.** Translation in channels, organization groups, and
support cases stops after the upgrade until then. Personal chats go on as before, with the installation's provider.

- To let organizations use the installation's provider, switch on **Offer AI provider to organizations** in the
  administration (`AI:OfferToOrganizations`). Each owner then chooses it under **Settings** → **AI translation**.
- The migration `Phase88AiProviders` adds `ai_settings` and `ai_usage`. It removes the copy of the original text from
  saved translations, and every translation whose message was edited or deleted since.
- API clients get new error codes, see below.

## Switching it on

An owner of the organization opens **Settings** → **AI translation** and chooses:

| Provider | Needed |
| --- | --- |
| Claude (Anthropic) | An API key and a model, `claude-opus-5-6` by default. An address only for a gateway of your own |
| Another service with an OpenAI-compatible interface | Its address, a model, and a key if it needs one. This includes self-hosted servers |
| The installation's provider | Nothing, if the installation's administrators offer it |

Before saving, one word is translated. A provider that does not answer correctly is not saved.

- **The key** is stored encrypted, never shown again, and in no log. Enter a new one to replace it. A saved key is only
  used for the same service at the same address, so nobody can redirect it.
- **Addresses** must be public and use `https`. They cannot lead into the server's own network, unless
  `Integrations:AllowPrivateNetworks` is on.
- **Switching off** stops every new request at once and deletes the key.

People also needed the permission **Translate messages** (`messages.translate`). Since
[Phase 89](phase-89-translation-across-apps.md) only personal chats need it.

## Who receives what

| Content | Receiver |
| --- | --- |
| The text of a message somebody asks to have translated, or of visible support messages with automatic translation on | The provider chosen by the organization; in personal chats the installation's |
| Code, links | Nobody. They are replaced by marks and put back |
| Names, files, earlier messages | Nobody, except names written in the text itself |
| Temporary private chats | Nobody. They are never sent to AI |

The conversation shows who receives the text before anything is sent, and whether it stays in the installation's own
network. If a provider fails, no other one is asked instead.

The requests to Claude do not switch on Anthropic's option to let another model answer a declined request, because an
organization would have to agree to that first. Anthropic keeps requests to Claude Opus 5.6 for 30 days; an organization
that agreed on no retention with Anthropic needs another model.

## Limits and usage

- The limit counts tokens, sent and received together, per calendar month (UTC).
- Owners get one email at 80% and one at 100%. After a changed limit they are warned again.
- At the limit, translation stops until the next month or until an owner raises it. Translations that exist stay
  available, and chat is not affected. The request that passes the limit is still answered.
- The settings show this month and earlier ones with usage. Self-hosted servers that do not report tokens are estimated.
- Usage of the installation's provider in personal chats has no limit.

## Translations and their messages

The message never changes. A translation is saved once per message and language. It is deleted when the message is
edited or deleted, also when that happens while the provider is still working.

If a provider loses or changes the mark of a link or a piece of code, the answer is not shown.

## API

- `GET`, `PUT`, `DELETE /api/v1/organizations/{id}/ai/translation`: settings and usage. Owners change them, owners and
  administrators read them.
- `GET /api/v1/conversations/{id}/translation`: whether messages can be translated, and who receives them.
- `POST /api/v1/conversations/{id}/messages/{messageId}/translate`: as before.

| Code | Status | Meaning |
| --- | --- | --- |
| `ai_off`, `ai_not_configured`, `ai_not_offered`, `ai_limit_reached` | 409 | Not available here |
| `ai_provider_unavailable`, `ai_request_rejected`, `ai_key_rejected`, `ai_rate_limited`, `ai_response_invalid`, `ai_declined` | 503 | The provider failed |

They replace `translation_provider_not_configured`, `translation_provider_unavailable`,
`translation_provider_rejected_request`, and `translation_response_invalid`.

## Known limits

- With many requests at once, the limit can be passed by the answers that were already under way.
- When the server stops in the middle of a request, its reserved tokens stay counted until the end of the month.
- A backup keeps deleted translations as long as it keeps the deleted messages.
- The installation's provider in the administration can now also be Claude. Its limit for response tokens includes the
  model's thinking, so 16,000 is recommended.

## To check with real accounts

1. Claude: switch on, translate a message with code and a link, and compare the usage with the Claude Console.
2. An OpenAI-compatible service: the same. Some newer models refuse `temperature` or `max_tokens`; the test before saving
   shows it.
3. A self-hosted server such as Ollama as the installation's provider.
4. A wrong key and a used-up quota: the settings show the reason, and chat works.
5. The quality of translations between the languages the pilot users write.
