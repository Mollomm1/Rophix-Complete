import React from "react";
import Popover from "../popover";

import { T } from "../../../i18n";
export default function SettingsPopover({
    open,
    anchorRef,
    onLogout
}) {
    return (
        <Popover
            open={open}
            anchorRef={anchorRef}
            className="settings-popover"
        >
            <div className="gotham-font">
                <ul
                    id="settings-popover-menu"
                    className="dropdown-menu"
                >
                    <li>
                        <a
                            className="rbx-menu-item"
                            href="/my/account"
                        >
                            {T("Common.AlertsAndOptions:Label.sSettings")}
                            <span className="notification-blue notification nav-setting-highlight hidden">
                                0
                            </span>
                        </a>
                    </li>

                    <li>
                        <a
                            className="rbx-menu-item"
                            href="/crossdevicelogin/ConfirmCode"
                        >
                            {T("Rophix.Account:Label.QuickLogin")}
                        </a>
                    </li>

                    <li>
                        <a
                            className="rbx-menu-item"
                            href="/info/help"
                        >
                            {T("Common.AlertsAndOptions:Label.sHelp")}
                        </a>
                    </li>

                    <li>
                        <a
                            className="rbx-menu-item logout-menu-item"
                            href="#"
                            onClick={event => {
                                event.preventDefault();
                                onLogout?.(event);
                            }}
                        >
                            {T("Authentication.AccountSwitch:Action.Logout")}
                        </a>
                    </li>
                </ul>
            </div>
        </Popover>
    );
}