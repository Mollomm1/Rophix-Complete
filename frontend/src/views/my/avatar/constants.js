import { T } from "../../../i18n";

const S = {
	"Heading.AvatarPageTitle": "Avatar Editor",
	"Label.ExploreAvatarShop": "Explore the avatar shop to find more clothes!",
	"Action.GetMore": "Get More",
	"Label.AskIfLoadingCorrectly": "Avatar isn't loading correctly?",
	"Label.RedrawUnavailable": "Avatar redraw is unavailable.",
	"Action.Redraw": "Redraw",
	"Label.SwitchAvatarType": "Switch between classic R6 avatar and more expressive next generation R15 avatar",
	"Message.Loading": "Loading...",
	"Message.Success": "Success",
	"Message.Warning": "Warning",
	"Action.Advanced": "Advanced",
	"Heading.Scaling": "Scaling",
	"Message.SelectEnableScaling": "Select R15 to enable scaling.",
	"Message.EmptyRecentItems": "You don't have any recent items.",
	"Message.EmptyListForItem": "You don't have this item: {itemType}",
	"Message.EmptyListOfOutfits": "You don't have any outfits. Try creating some!",
	"Message.FailedLoadAssets": "Failed to load assets list.",
	"Message.FailedLoadRecent": "Failed to load recent items.",
	"Message.ErrorUpdateWorn": "Error while updating worn items.",
	"Message.FailedUpdateBodyColor": "Failed to update skin tone.",
	"Message.FailedUpdateScales": "Failed to update scales.",
	"Message.FailedUpdateType": "Failed to update avatar type.",
	"Message.RedrawFloodchecked": "You have redrawn your avatar too many times, please try again later.",
	"Message.RedrawThumbnailFailed": "Failed to redraw thumbnail.",
	"Message.PageUnavailable": "The avatar page is temporarily unavailable.",
	"Heading.CreateNewOutfit": "Create New Outfit",
	"Heading.EquipEmotes": "Equip Emotes",
	"Message.ChooseEmoteSlotOrEmote": "Choose a slot or an Emote",
	"Message.ChooseEmote": "Choose an Emote",
	"Message.ChooseEmoteSlot": "Choose a slot",
	"Label.YourEmotes": "Your Emotes",
	"Message.ErrorLoadEmotes": "Failed to load emotes.",
	"Message.SuccessEquipEmote": "Equipped Emote",
	"Message.ErrorEquipEmote": "Failed to equip emote, please try again later.",
	"Message.SuccessUnequipEmote": "Unequipped emote",
	"Message.ErrorUnequipEmote": "Failed to unequip emote.",
	"Description.CreateNewOutfit": "An outfit will be created from your avatar's current appearance.",
	"Heading.RenameOutfit": "Rename Outfit",
	"Description.RenameOutfit": "Choose a new name for your outfit.",
	"Heading.UpdateOutfit": "Update Outfit",
	"Heading.DeleteOutfit": "Delete Outfit",
	"Label.NamePlaceholderOutfit": "Name your outfit",
	"Action.Create": "Create",
	"Action.Rename": "Rename",
	"Action.Update": "Update",
	"Action.Delete": "Delete",
	"Action.Cancel": "Cancel",
	"Action.Done": "Done",
	"Message.SuccessCreateOutfit": "Created outfit",
	"Message.SuccessRenameOutfit": "Renamed outfit",
	"Message.SuccessUpdatedOutfit": "Updated outfit",
	"Message.SuccessDeleteOutfit": "Deleted outfit",
	"Message.SuccessWoreOutfit": "Successfully wore outfit",
	"Message.ErrorCreateOutfit": "Unable to create outfit, try again later.",
	"Message.ErrorRenameOutfit": "Failed to rename outfit.",
	"Message.ErrorUpdateOutfit": "Outfit update failed, please try again later.",
	"Message.FailedDeleteOutfit": "Failed to delete outfit.",
	"Message.ErrorWearOutfit": "Failed to wear outfit.",
	"Message.SuccessWoreCostume": "Successfully wore costume",
	"Message.ErrorLoadOutfits": "Failed to load outfits.",
	"Message.ReachedMaxOutfits": "You have reached the maximum number of outfits.",
	"Message.InvalidOutfitName": "Name must be appropriate and less than 100 characters.",
	"Heading.AdvancedOptions": "Advanced Options",
	"Heading.SkinToneBodyParts": "Skin Tone by Body Parts",
	"Label.Head": "Head", "Label.Torso": "Torso",
	"Label.LeftArm": "Left Arm", "Label.RightArm": "Right Arm",
	"Label.LeftLeg": "Left Leg", "Label.RightLeg": "Right Leg",
	"Label.Height": "Height", "Label.Width": "Width", "Label.Proportions": "Proportions", "Label.BodyType": "Body Type"
};

// Feature.Avatar strings (2021 avatar editor), "Feature.Avatar:*" keeps the whole namespace in the locale files
export function t(key, vars) {
	return T("Feature.Avatar:" + key, vars);
}

export function tl(english) {
	return english ? T("Feature.Avatar:Label.Menu." + english.replace(/[^A-Za-z0-9]/g, "")) : english;
}

export const assetTypeIds = {
	"T-Shirt": 2, "Hat": 8, "Shirt": 11, "Pants": 12, "Head": 17, "Face": 18, "Gear": 19,
	"Torso": 27, "Right Arm": 28, "Left Arm": 29, "Left Leg": 30, "Right Leg": 31, "Package": 32,
	"Hair Accessory": 41, "Face Accessory": 42, "Neck Accessory": 43, "Shoulder Accessory": 44,
	"Front Accessory": 45, "Back Accessory": 46, "Waist Accessory": 47,
	"Climb Animation": 48, "Fall Animation": 50, "Idle Animation": 51, "Jump Animation": 52,
	"Run Animation": 53, "Swim Animation": 54, "Walk Animation": 55, "Emote Animation": 61
};

export const singleSlotTypes = new Set([2, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 48, 50, 51, 52, 53, 54, 55]);
export const accessoryTypes = new Set([8, 41, 42, 43, 44, 45, 46, 47]);
export const maxAccessories = 10;

export const tabs = [
	{
		label: "Recent", name: "Recent", tabType: "Recent",
		subCategoryMenu: [
			{ name: "All", label: "All" }, { name: "Accessories", label: "Accessories" },
			{ name: "Clothing", label: "Clothing" }, { name: "BodyParts", label: "Body Parts" },
			{ name: "AvatarAnimations", label: "Animations" }, { name: "Outfits", label: "Outfits" }
		]
	},
	{
		label: "Clothing", name: "Clothing", tabType: "Assets", menuType: "Nested",
		categoryRows: [
			{
				title: "Accessories", name: "Accessories", subCategoryMenu: [
					{ name: "Hats", label: "Hat", fullLabel: "Hat Accessories", assetType: "Hat" },
					{ name: "Hair", label: "Hair", fullLabel: "Hair Accessories", assetType: "Hair Accessory" },
					{ name: "Face", label: "Face", fullLabel: "Face Accessories", assetType: "Face Accessory" },
					{ name: "Neck", label: "Neck", fullLabel: "Neck Accessories", assetType: "Neck Accessory" },
					{ name: "Shoulder", label: "Shoulders", fullLabel: "Shoulder Accessories", assetType: "Shoulder Accessory" },
					{ name: "Front", label: "Front", fullLabel: "Front Accessories", assetType: "Front Accessory" },
					{ name: "Back", label: "Back", fullLabel: "Back Accessories", assetType: "Back Accessory" },
					{ name: "Waist", label: "Waist", fullLabel: "Waist Accessories", assetType: "Waist Accessory" }
				]
			},
			{
				title: "Clothes", name: "Clothing", subCategoryMenu: [
					{ name: "Shirts", label: "Shirts", assetType: "Shirt" },
					{ name: "Pants", label: "Pants", assetType: "Pants" },
					{ name: "T-Shirts", label: "T-Shirts", assetType: "T-Shirt" }
				]
			},
			{
				title: "Gear", name: "Gear", subCategoryMenu: [
					{ name: "Gear", label: "Gear", assetType: "Gear" }
				]
			}
		]
	},
	{
		label: "Body", name: "Body", tabType: "Assets", menuType: "Nested",
		categoryRows: [
			{
				title: "Parts", name: "BodyParts", subCategoryMenu: [
					{ name: "Face", label: "Face", assetType: "Face", fullLabel: "Faces" },
					{ name: "Head", label: "Head", assetType: "Head", fullLabel: "Heads" },
					{ name: "Torso", label: "Torso", assetType: "Torso", fullLabel: "Torsos" },
					{ name: "LeftArms", label: "Left Arms", assetType: "Left Arm", fullLabel: "Left Arms" },
					{ name: "RightArms", label: "Right Arms", assetType: "Right Arm", fullLabel: "Right Arms" },
					{ name: "LeftLegs", label: "Left Legs", assetType: "Left Leg", fullLabel: "Left Legs" },
					{ name: "RightLegs", label: "Right Legs", assetType: "Right Leg", fullLabel: "Right Legs" }
				]
			},
			{
				title: "Appearance", name: "Appearance", subCategoryMenu: [
					{ name: "BodyColors", label: "Skin Tone" },
					{ name: "Scale", label: "Scale" }
				]
			},
			{
				title: "Packages", name: "Packages", subCategoryMenu: [
					{ name: "Package", label: "Packages", assetType: "Package", fullLabel: "Packages" }
				]
			}
		]
	},
	{
		label: "Animations", name: "AvatarAnimations", tabType: "Assets",
		subCategoryMenu: [
			{ name: "Walk", label: "Walk", fullLabel: "Walk Animations", assetType: "Walk Animation" },
			{ name: "Run", label: "Run", fullLabel: "Run Animations", assetType: "Run Animation" },
			{ name: "Fall", label: "Fall", fullLabel: "Fall Animations", assetType: "Fall Animation" },
			{ name: "Jump", label: "Jump", fullLabel: "Jump Animations", assetType: "Jump Animation" },
			{ name: "Swim", label: "Swim", fullLabel: "Swim Animations", assetType: "Swim Animation" },
			{ name: "Climb", label: "Climb", fullLabel: "Climb Animations", assetType: "Climb Animation" },
			{ name: "Idle", label: "Idle", fullLabel: "Idle Animations", assetType: "Idle Animation" },
			{ name: "Emote", label: "Emotes", fullLabel: "Emotes", assetType: "Emote Animation" }
		]
	},
	{
		label: "Outfits", name: "Outfits", tabType: "Outfits",
		subCategoryMenu: [
			{ name: "MyCostumes", label: "My Costumes" },
			{ name: "PresetCostumes", label: "Preset Costumes" } // owned bundles
		]
	}
];

export const bodyParts = [
	{ key: "headColorId", label: "Label.Head" },
	{ key: "torsoColorId", label: "Label.Torso" },
	{ key: "leftArmColorId", label: "Label.LeftArm" },
	{ key: "rightArmColorId", label: "Label.RightArm" },
	{ key: "leftLegColorId", label: "Label.LeftLeg" },
	{ key: "rightLegColorId", label: "Label.RightLeg" }
];

export const scaleDefs = [
	{ key: "height", label: "Label.Height" },
	{ key: "width", label: "Label.Width" },
	{ key: "head", label: "Label.Head" },
	{ key: "proportion", label: "Label.Proportions" },
	{ key: "bodyType", label: "Label.BodyType" }
];
