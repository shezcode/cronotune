# Human oversight: rejecting an agent's unrealistic merge blocker

**Date:** 2026-10-29  
**Context:** Review of [PR #178](https://github.com/shezcode/cronotune/pull/178), combining fixes for issues #59–#62.  
**Use in the memoria:** Critical evaluation of AI recommendations; human ownership of engineering decisions.

## What happened

Issue #59 fixed a real problem: if the Host left a Lobby while the remaining Seats had joined over REST but had not yet attached over the hub, the room could remain without a Host. The fix assigned the role when a remaining Seat attached.

While reviewing the combined PR, the agent found another sequence: create a room, let a friend join and attach before the creator has ever joined, then let the creator join. The friend would become Host and keep the role. This differed from the written rule that the creator is the initial Host.

The agent reproduced that sequence against the real coordinator, classified it as **must fix**, and recommended distinguishing “creator has not joined yet” from “previous Host left.” That would require additional state or equivalent logic, plus a regression test.

## Condensed exchange (paraphrased)

- **Agent:** A friend can take the Host role before the creator first joins. This contradicts the documented rule, so the PR should not ship until it is fixed.
- **Developer:** How would the friend obtain the room code before the creator joins? The creator cannot share a code the UI has not shown them yet.
- **Agent, after checking the UI:** The normal creation flow seats and attaches the creator before opening the Lobby, where the code and Invite appear. The reproduction supplied the friend with information that the normal UI had not exposed. The finding should not block the PR.

## What the code established

The normal creation flow was:

1. Create the room and receive its code internally.
2. Join over REST. This assigns the creator the Host role.
3. Attach the creator's hub connection.
4. Navigate to the Lobby, where the player can see the code and copy the Invite.

The creator therefore already holds the Host role before they can share the code through the app. A friend's faster connection afterward does not reproduce the reported problem.

Source evidence at revision `9804424ba22e87d243dfcac295df9f6e91e5982d`:

- [Room creation and navigation ordering](https://github.com/shezcode/cronotune/blob/9804424ba22e87d243dfcac295df9f6e91e5982d/frontend/client/src/app/features/play/play.ts#L178-L220).
- [REST join followed by hub attachment](https://github.com/shezcode/cronotune/blob/9804424ba22e87d243dfcac295df9f6e91e5982d/frontend/client/src/app/state/room-session.ts#L77-L88).
- [Host assignment when the creator is seated](https://github.com/shezcode/cronotune/blob/9804424ba22e87d243dfcac295df9f6e91e5982d/backend/src/Cronotune.Application/Game/GameSession.cs#L255-L259).
- [Room code and Invite controls in the Lobby](https://github.com/shezcode/cronotune/blob/9804424ba22e87d243dfcac295df9f6e91e5982d/frontend/client/src/app/features/lobby/lobby.ts#L74-L87).

## Decision and defense point

The agent withdrew the merge blocker and changed its verdict to **Ship**. No extra application state or behavioral change was added in response to that recommendation; the original issue #59 fix remained intact.

The developer did not reject the observation without evidence. They challenged an unstated assumption—how another player would know the room code—and prompted a check of the complete user journey. The agent had demonstrated that a sequence was technically possible through direct API calls, but had not established its reachability through ordinary use of the app.

**Possible wording for the defense:** “I did not treat a reproducible agent finding as an automatic requirement. I checked whether its preconditions could arise in the actual user flow. That exposed an artificial assumption in the reproduction and prevented an unnecessary change.”

**Limit:** The exchange did not prove that the API-level sequence was impossible. It established that the demonstrated case bypassed the normal UI flow and did not justify blocking this PR. No manual browser reproduction of that edge case was performed.
