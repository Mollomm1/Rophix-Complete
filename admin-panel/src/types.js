import { t } from "./i18n";

// asset types the panel knows; shop = can be an avatar shop listing. names go through t() at render
export const ASSET_TYPES = [
	{ id: 8, name: "Hat", shop: true },
	{ id: 41, name: "Hair Accessory", shop: true },
	{ id: 42, name: "Face Accessory", shop: true },
	{ id: 43, name: "Neck Accessory", shop: true },
	{ id: 44, name: "Shoulder Accessory", shop: true },
	{ id: 45, name: "Front Accessory", shop: true },
	{ id: 46, name: "Back Accessory", shop: true },
	{ id: 47, name: "Waist Accessory", shop: true },
	{ id: 2, name: "T-Shirt", shop: true },
	{ id: 11, name: "Shirt", shop: true },
	{ id: 12, name: "Pants", shop: true },
	{ id: 18, name: "Face", shop: true },
	{ id: 17, name: "Head", shop: true },
	{ id: 27, name: "Torso", shop: true },
	{ id: 28, name: "Right Arm", shop: true },
	{ id: 29, name: "Left Arm", shop: true },
	{ id: 30, name: "Left Leg", shop: true },
	{ id: 31, name: "Right Leg", shop: true },
	{ id: 19, name: "Gear", shop: true },
	{ id: 32, name: "Package", shop: true },
	{ id: 48, name: "Climb Animation", shop: true },
	{ id: 50, name: "Fall Animation", shop: true },
	{ id: 51, name: "Idle Animation", shop: true },
	{ id: 52, name: "Jump Animation", shop: true },
	{ id: 53, name: "Run Animation", shop: true },
	{ id: 54, name: "Swim Animation", shop: true },
	{ id: 55, name: "Walk Animation", shop: true },
	{ id: 61, name: "Emote", shop: true },
	{ id: 1, name: "Image" },
	{ id: 13, name: "Decal" },
	{ id: 3, name: "Audio" },
	{ id: 4, name: "Mesh" },
	{ id: 40, name: "Mesh Part" },
	{ id: 10, name: "Model" },
	{ id: 24, name: "Animation" },
	{ id: 9, name: "Place" },
	{ id: 34, name: "Game Pass" },
	{ id: 38, name: "Plugin" },
	{ id: 5, name: "Lua" },
	{ id: 21, name: "Badge" },
];

const byId = {};
ASSET_TYPES.forEach(x => { byId[x.id] = x; });

export const typeName = id => (byId[id] ? t(byId[id].name) : t("Type {id}", { id }));
export const isShop = id => !!(byId[id] && byId[id].shop);

// what the preview pane offers for a type
export const CLOTHING = [2, 11, 12];
export const IMAGE_TYPES = [1, 13, 18];
export const NO_3D = [1, 3, 5, 9, 21, 34, 38, 24];

// asset review states (assetdelivery Assets.ModerationStatus)
export const REVIEW = { 0: "Approved", 1: "Pending review", 2: "Rejected" };
