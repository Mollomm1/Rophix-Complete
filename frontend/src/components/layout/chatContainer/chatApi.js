import { apiCall } from "../../../stores/AuthStore";

export function makeChatApi(apiUrl) {
	const call = (service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	});
	const ids = list => list.map(id => "conversationIds=" + id).join("&");
	return {
		conversations: () => call("chat", "/v2/get-user-conversations?pageNumber=1&pageSize=30"),
		latest: convIds => convIds.length ? call("chat", "/v2/multi-get-latest-messages?pageSize=1&" + ids(convIds)) : Promise.resolve([]),
		unreadCount: () => call("chat", "/v2/get-unread-conversation-count"),
		messages: (conversationId, before) => call("chat", "/v2/get-messages?conversationId=" + conversationId + "&pageSize=30" + (before ? "&exclusiveStartMessageId=" + before : "")),
		send: (conversationId, message) => call("chat", "/v2/send-message", "POST", { conversationId, message }),
		markRead: (conversationId, endMessageId) => call("chat", "/v2/mark-as-read", "POST", { conversationId, endMessageId }),
		typing: (conversationId, isTyping) => call("chat", "/v2/update-user-typing-status", "POST", { conversationId, isTyping }),
		typingStatus: convIds => convIds.length ? call("chat", "/v2/typing-status?" + ids(convIds)) : Promise.resolve([]),
		startOneToOne: participantUserId => call("chat", "/v2/start-one-to-one-conversation", "POST", { participantUserId }),
		startGroup: (participantUserIds, title) => call("chat", "/v2/start-group-conversation", "POST", { participantUserIds, title }),
		rename: (conversationId, newTitle) => call("chat", "/v2/rename-group-conversation", "POST", { conversationId, newTitle }),
		addUsers: (conversationId, participantUserIds) => call("chat", "/v2/add-to-conversation", "POST", { conversationId, participantUserIds }),
		removeUser: (conversationId, participantUserId) => call("chat", "/v2/remove-from-conversation", "POST", { conversationId, participantUserId }),
		friends: userId => call("friends", "/v1/users/" + userId + "/friends"),
		games: universeIds => call("games", "/v1/games?universeIds=" + universeIds.join(",")),
		presence: userIds => userIds.length ? call("presence", "/v1/presence/users", "POST", { userIds }) : Promise.resolve({ userPresences: [] })
	};
}

export function briefTime(iso) {
	if (!iso) return "";
	const d = new Date(iso);
	const now = new Date();
	if (d.toDateString() === now.toDateString()) return d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
	if (now - d < 6 * 864e5) return d.toLocaleDateString("en-US", { weekday: "short" });
	return (d.getMonth() + 1) + "/" + d.getDate();
}

export const PRESENCE_ICON = { 1: "online", 2: "game", 3: "studio" };
