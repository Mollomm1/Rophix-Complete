import { T } from "../../i18n";

const ERRORS = {
    1: "Rophix.Redeem:Error.Invalid",
    2: "Rophix.Redeem:Error.AlreadyRedeemed",
    3: "Rophix.Redeem:Error.NotAnymore",
    4: "Rophix.Redeem:Error.OwnEverything",
    5: "Rophix.Redeem:Error.TurnedOff",
};

export function redeemedText(r) {
    const names = (r.items || []).map(i => i.name).join(", ");
    const lines = [];
    if (r.creditAdded > 0) lines.push(T("Rophix.Redeem:Label.RedeemedCredit", { amount: "$" + Number(r.creditAdded).toFixed(2) }));
    else if (r.robuxAdded > 0 && names) lines.push(T("Rophix.Redeem:Label.GotRobuxAndItems", { robux: Number(r.robuxAdded).toLocaleString(), items: names }));
    else if (r.robuxAdded > 0) lines.push(T("Rophix.Redeem:Label.GotRobux", { robux: Number(r.robuxAdded).toLocaleString() }));
    else if (names) lines.push(T("Rophix.Redeem:Label.GotItems", { items: names }));
    const had = (r.alreadyOwned || []).map(i => i.name).join(", ");
    if (had) lines.push(T("Rophix.Redeem:Label.AlreadyHad", { items: had }));
    return lines.join(" ") || r.successMsg;
}

export function redeemErrorText(err) {
    const code = err && err.body && err.body.errors && err.body.errors[0] ? err.body.errors[0].code : null;
    if (ERRORS[code]) return T(ERRORS[code]);
    return err && err.message ? err.message : T("Rophix.Checkout:Label.AnErrorHasOccured");
}
