import { T } from "./index";

const PARTS = {
	"Clothing": "Feature.Catalog:Label.Clothing", "Accessory": "Common.AssetTypes:Label.Accessory", "Body Part": "Rophix.Catalog:Label.BodyPart",
	"Animation": "Common.AssetTypes:Label.Animation", "T-Shirt": "Common.AssetTypes:Label.TShirt", "Hat": "Common.AssetTypes:Label.Hat",
	"Shirt": "Common.AssetTypes:Label.Shirt", "Pants": "Common.AssetTypes:Label.Pants", "Head": "Common.AssetTypes:Label.Head",
	"Face": "Common.AssetTypes:Label.Face", "Torso": "Common.AssetTypes:Label.Torso", "Right Arm": "Common.AssetTypes:Label.RightArm",
	"Left Arm": "Common.AssetTypes:Label.LeftArm", "Left Leg": "Common.AssetTypes:Label.LeftLeg", "Right Leg": "Common.AssetTypes:Label.RightLeg",
	"Hair": "Common.AssetTypes:Label.Hair", "Neck": "Common.AssetTypes:Label.Neck", "Shoulder": "Common.AssetTypes:Label.Shoulder",
	"Front": "Common.AssetTypes:Label.Front", "Back": "Common.AssetTypes:Label.Back", "Waist": "Common.AssetTypes:Label.Waist",
	"Climb": "Common.AssetTypes:Label.Climb", "Fall": "Common.AssetTypes:Label.Fall", "Idle": "Common.AssetTypes:Label.Idle",
	"Jump": "Common.AssetTypes:Label.Jump", "Run": "Common.AssetTypes:Label.Run", "Swim": "Common.AssetTypes:Label.Swim",
	"Walk": "Common.AssetTypes:Label.Walk", "Emote": "Common.AssetTypes:Label.Emote", "Gear": "Common.AssetTypes:Label.Gear",
	"Package": "Common.AssetTypes:Label.Package", "Image": "Common.AssetTypes:Label.Image", "Audio": "Common.AssetTypes:Label.Audio",
	"Mesh": "Common.AssetTypes:Label.Mesh", "Place": "Common.AssetTypes:Label.Place", "Model": "Common.AssetTypes:Label.Model",
	"Decal": "Common.AssetTypes:Label.Decal", "Plugin": "Common.AssetTypes:Label.Plugin", "Mesh Part": "Common.AssetTypes:Label.MeshPart",
	"Video": "Common.AssetTypes:Label.Video", "Asset": "Rophix.Catalog:Label.Asset", "Costume": "Rophix.Catalog:Label.Costume",
	"Badge": "Common.AssetTypes:Label.Badge", "Pass": "Common.AssetTypes:Label.GamePass", "Item": "Feature.Groups:Heading.Item",
};

export function assetTypeLabel(english) {
	if (!english) return english;
	return english.split(" | ").map(p => (PARTS[p] ? T(PARTS[p]) : p)).join(" | ");
}
