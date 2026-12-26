# Phase 89: Translation across the apps

People read chats and threads in their own language, on the web and in the mobile app. The original is always one click
away. It builds on the AI providers of [Phase 88](phase-88-ai-providers.md); see
[ADR-053](../ADR.md#adr-053-translation-for-each-reader) for the decisions.

> **Not yet used with a real AI account or on a real phone.** The provider is simulated in all tests. The mobile app's
> logic is tested, but its screens have not been tried on a device.

## Reading in your language

- **One message:** choose **Translate to …** on the message (in the app: hold the message). The translation takes the
  place of the text and is marked **Translated to …**. **Show original** puts the original below it.
- **A whole chat:** choose **Translate this chat for me** in the chat's menu (in the app: 🌐 at the top). It is off at
  first and applies to you only, on all your devices, until you switch it off or leave the chat. Only messages you see
  on the screen are translated, not the whole history.
- **Threads** follow the setting of their chat.
- **Your language:** **Translate messages into** in your account settings, on the web and in the app. At first it is
  your display language. 40 languages are offered, also ones the interface does not have.

Before your text goes to a provider for the first time, you are asked and told who receives it. You are asked again on
another device, and when the provider changes.

Your own messages are not translated. Neither are quoted excerpts, the chat list, search results, and notifications.

## Who may translate

| Chat | Who |
| --- | --- |
| Channels, groups, and support cases of an organization | Every member and guest who can read the chat, once an owner switched AI on. New in this phase: the permission `messages.translate` is no longer needed |
| Personal chats | People with `messages.translate`, because the installation pays |
| Temporary private chats | Nobody. They are never sent to AI |
| Website visitors | Not offered |

**When upgrading:** in an organization with AI switched on, more people can now translate. Its monthly limit still
applies.

A translation is saved for each message and language, so it is paid for once, however many people read it.

## What stays unchanged

Code, links, email links, and mentions of people are not sent. They are replaced by marks and put back at their place;
an answer that loses one is not shown. Bold text, lists, and line breaks are sent, and the provider is told to keep them.
That depends on the model and is part of the quality check with pilot users.

## When something fails

- If the provider does not answer, automatic translation pauses for the whole chat with one note and **Retry**, instead
  of failing on every message.
- At the organization's monthly limit, the chat says so. Translations already on the screen stay.
- If the text already is in your language, you see it unchanged.

## API

- `GET /api/v1/conversations/{id}/translation` also returns `automatic`. Without permission it now answers with
  `available: false` and the reason `ai_not_allowed`, instead of 403.
- `PUT /api/v1/conversations/{id}/translation` with `{ automatic }`: for the caller only.
- `POST …/messages/{messageId}/translate` accepts only the offered languages; others return `language_invalid`.
- `translationLanguage` in the preferences: a language, or `display` to follow the display language.

The migration `Phase89TranslationForReaders` adds one column to `user_profiles` and one to `conversation_participants`.

## Known limits

- Support cases keep their own switch, **Always translate support messages**, saved in the browser, until Phase 90. It
  now uses the account's language. The mobile app offers only single translations there.
- The language list has no regional variants, such as Brazilian Portuguese or traditional Chinese.
- A change made on one device shows on another the next time the chat is opened.

## To check with a real account and phone

1. Translate a chat with code, links, mentions, bold text, and lists; compare with the original.
2. On an iPhone and an Android phone: translate one message, a chat, and a thread; show the original; change the
   language in the settings.
3. A right-to-left language such as Arabic on both.
