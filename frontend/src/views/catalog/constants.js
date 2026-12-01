import { T } from "../../i18n";
// eslint-disable-next-line no-unused-vars
const S = {
	"Heading.AvatarShop": "Avatar Shop",
	"Heading.CatalogCategory": "Category",
	"Action.BuyRobux": "Buy Rophux",
	"Action.ViewAllItems": "View All Items",
	"Action.Go": "Go",
	"Label.SearchField": "Search",
	"Label.Filter.Filters": "Filters",
	"Label.Filter.Category": "Category",
	"Label.Filter.Filter": "Filter",
	"Label.Filter.Sorting": "Sorting",
	"Label.Filter.ByTime": "By Time",
	"Action.Filter.Cancel": "Cancel",
	"Action.Filter.Apply": "Apply",
	"Label.Filter.Creator": "Creator",
	"Label.Filter.Genre": "Genre",
	"Label.AllGenres": "All Genres",
	"Label.Filter.Price": "Price",
	"Label.Filter.PriceMin": "Min",
	"Label.Filter.PriceMax": "Max",
	"Label.Filter.UnavailableItems": "Unavailable Items",
	"Label.Filter.Show": "Show",
	"Label.Filter.Hide": "Hide",
	"Label.Username": "Username",
	"Label.FeaturedItemsOnRoblox": "Featured Items on {roblox}",
	"Label.AllFeaturedItems": "View All Featured Items",
	"Label.Card.Remaining": "Remaining:",
	"Label.Card.PriceWas": "Was",
	"Label.ByCreatorLink": "By",
	"Label.BreadCrumb.Free": "Free",
	"Label.BreadCrumb.PriceAbove": "{price} and above",
	"Label.BreadCrumb.PriceBelow": "{price} and below",
	"Response.NoItemsFound": "No items found.",
	"Response.TemporarilyUnavailable": "Catalog temporarily unavailable. Please try again later.",
	"Response.GenericError": "An error occurred. Please try again later.",
	"Response.Error.Filter": "Errors exist in Filter tab"
};

// "Feature.Catalog:*" (english in tools/i18n/site_en.json, S above is the same text for reference)
export function t(key, vars) {
	return T("Feature.Catalog:" + key, vars);
}

export function priceStatusText(s) {
	if (s === "Free") return T("Feature.Item:Label.Free");
	if (s === "Off Sale" || s === "Offsale") return T("Feature.Inventory:Label.Offsale");
	if (s === "No Resellers") return T("Feature.Catalog:LabelNoResellers");
	return s;
}

export const PAGE_SIZE = 30;

export const Q = {
	category: "Category", subcategory: "Subcategory", keyword: "Keyword", sortType: "SortType",
	sortAggregation: "SortAggregation", currencyType: "CurrencyType", pxMin: "PxMin", pxMax: "PxMax",
	creatorName: "CreatorName", creatorId: "CreatorID", includeNotForSale: "IncludeNotForSale", page: "PageNumber", genres: "Genres"
};

export function slug(name) {
	return (name || "item").replace(/[^a-zA-Z0-9]+/g, "-").replace(/^-+|-+$/g, "") || "item";
}
