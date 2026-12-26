# Phase 130: Start conversations in the app

The mobile app can now start a chat by itself. People find others, ask them to be a contact and answer requests on the
phone. A new contact request is announced on phones, in browsers and in the navigation.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## In the app

- **New chat** on the chat list, and **Contacts** beside the search field, open the same screen.
- **Contacts** and **Colleagues** are listed by name, a colleague with the organization you share. A tap opens the direct
  chat, or creates it. Colleagues do not need to be contacts; that chat belongs to the organization, as on the web.
- The search field filters both lists, without regard to accents and capitals. An exact email address also finds people
  outside your organizations. They appear under **Other people** with **Add**.
- **Requests** shows the requests for you, with **Accept** and **Decline**, and those you sent, with **Cancel request**.
- If two people ask each other, they are contacts at once.

Removing and blocking people is still done on the web. Blocking comes to the app with Phase 131.

## Contact requests are announced

| Where | What |
| --- | --- |
| App | A count on **Contacts** in the chat list and on **Requests** |
| Web | A count on **Contacts** in the navigation, and an alert when a request arrives while you are on another page |
| Phones and browsers, while you are away | A notification: "Ana wants to add you as a contact". It opens the requests |

- Quiet hours hold the notification back. It is not sent later, but the count is there.
- Asking the same person again within a day does not send a second notification, for example after taking a request back.
- The person who asked is not told about a refusal.
- There is no email about contact requests.

## API

- New event on `/hubs/chat`: `ContactsChanged` with `{ version }`. Your contacts or contact requests changed, so load them
  again. A refusal, a removed contact and a block are only sent to the devices of the person who did it.
- Pushes about contact requests have the `url` `/contacts?tab=requests`.
- The endpoints for contacts, requests and direct chats have not changed.

## Upgrading

There is no migration and nothing to set. The new screen also works with an older server, but without live updates and
notifications for requests.

## Known limits

- Profile pictures are not shown in the app yet; initials are used, as before.
- Groups, channels and invitations follow in Phase 136.

## To check on real phones

1. The chat list and the contacts screen on a small Android phone and on an iPhone, with large text switched on.
2. The keyboard and the search field, with an email address.
3. A contact request while the app is closed: the notification arrives and opens the requests.
4. TalkBack and VoiceOver: names, buttons and counts are read out.
