# Phase 90: Support cases in two languages

Agents read a case in their own language and answer in the customer's. A reply is translated first, the agent checks it,
and only then does it go out. Both texts are kept. It builds on the AI providers of [Phase 88](phase-88-ai-providers.md)
and the reading language of [Phase 89](phase-89-translation-across-apps.md); see
[ADR-054](../ADR.md#adr-054-support-cases-in-two-languages) for the decisions.

> **Built, and switched off in every organization.** The quality check with pilot users is still open, and no real AI
> account has been used: the provider is simulated in all tests. Do the check below before customers get translations.

## Switching it on

Under **AI translation** in the organization's settings, owners choose **Translate support cases**. Translation itself has
to be on. A note asks them to check the quality first, and the change is recorded in the audit log. Switching AI
translation off also switches this off; changing the provider or the limit does not.

## Reading a case

- Messages are translated into the agent's reading language as they come into view, with **Show original**. No agent has
  to switch this on. The bar at the top names who receives the text.
- **Stop for all cases** shows cases as written, for this agent only and on all their devices.
- **Customer writes in** shows the customer's language. The AI provider recognizes it from the customer's last messages,
  once. An agent can correct it, and a known language is never replaced by a recognized one.
- If the customer writes in the agent's language, nothing is translated or sent to the provider.

## Answering

1. The agent writes in their own language and sends as usual.
2. **Check the translation before it is sent** shows both texts. The translation can be corrected. **Translate back to
   check** shows what it says in the agent's language.
3. **Send translation** sends it. **Send as written** sends the agent's own text. **Change my text** goes back to the draft.

If the text already is in the customer's language, it is sent without this step. If the provider fails, the reason is
shown and the agent can retry or send the text as written. Nothing is ever sent without the agent.

## Who sees what

| | Customer | Team |
| --- | --- | --- |
| The translation that was sent | Yes, marked **This answer was translated.** | Yes, marked **Sent as a translation** |
| What the agent wrote | Never | **Show what was written** |

The agent's text is not part of a message in the API or in live updates, because customers receive the same messages. The
team reads it at an address of its own. It is erased, and restored, together with the message. Exports of a case contain
both texts. Emailed replies carry the translation and the mark, in English like the rest of that footer.

Zendesk, webhooks and the API for integrations get the translation that was sent, not the agent's text.

## API

- `PUT /api/v1/organizations/{id}/ai/translation/support` with `{ enabled }` (owners); `supportCases` in the settings.
- `GET /api/v1/conversations/{id}/translation` returns `support: { customerLanguage }` in a translated case, otherwise
  `null`. There, `automatic` is the agent's choice for all cases and `PUT` changes it.
- `POST …/customer-language/recognize`, `PUT …/customer-language` with `{ language }`.
- `POST …/translate-text` with `{ text, targetLanguage }`: nothing is saved or sent to the customer.
- `POST …/messages` accepts `originalBody` and `translatedTo` together; messages have `translatedTo`.
- `GET …/originals`: what agents wrote, for the newest 500 translated replies.
- New error code: `support_translation_off`.

The migration `Phase90SupportTranslation` adds columns to `ai_settings`, `conversations`, `conversation_events`,
`deleted_messages` and `user_profiles`. Nothing is switched on by it.

## Changed

The browser-only switch **Always translate support messages** is gone. Where cases are not translated both ways, an agent
can use **Translate this chat for me** in the menu of a case, as in every other chat.

## Known limits

- The mobile app shows cases translated and marks translated replies, but it sends replies as written: checking a
  translation is available on the web only.
- A reply that is translated cannot be sent at a later time.
- Editing a sent translation changes what the customer reads; the agent's own text stays as it was.
- Search finds the text that was sent, not what the agent wrote.
- Internal notes, saved replies, and the case list are not translated. A saved reply put into an answer is translated
  with it.

## Quality check before switching it on

1. Choose the languages your customers use most. For each, ask one person who knows it well.
2. In a test organization with a real provider, go through at least 20 typical cases for each language: orders with
   numbers and dates, complaints, polite and informal forms, links, lists, and very short messages.
3. For every reply, compare what the agent wrote with what the customer would get. Note wrong meaning, wrong numbers or
   names, and a wrong tone.
4. Agree beforehand on what is good enough. Wrong meaning, numbers or names should not occur at all.
5. Check that the customer's language was recognized, also from short messages and mixed languages.
