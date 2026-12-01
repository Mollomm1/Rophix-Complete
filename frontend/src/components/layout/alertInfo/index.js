import { T } from "../../../i18n";
import React, { useEffect, useState } from 'react'
import { useConfigStore } from "../../../stores/ConfigStore";

function AlertInfo() {
  const { apiUrl } = useConfigStore();
  const [text, setText] = useState("");

  useEffect(() => {
    let dead = false;
    fetch(apiUrl("clientsettings", "/v2/settings/application/Site"))
      .then(r => (r.ok ? r.json() : null))
      .then(d => {
        const s = d && d.applicationSettings;
        if (!dead && s && typeof s.FStringSiteAlertText === "string") setText(s.FStringSiteAlertText.trim());
      })
      .catch(() => { });
    return () => { dead = true; };
  }, []);

  return (
    <div className="alert-container">
        {text && (
            <div>
                <div className="alert-info" role="alert">{text}</div>
            </div>
        )}
        <noscript>
            <div>
                <div className="alert-info" role="alert">
                    {T("Rophix.Layout:Label.PleaseEnableJavascriptToUseAll")}
                </div>
            </div>
        </noscript>
    </div>
  )
}

export default AlertInfo
