import React, { useEffect, useState } from "react";
import { t, scaleDefs } from "../../constants";

export default function Scaling({ rules, scales, enabled, loaded, onCommit }) {
	const [vals, setVals] = useState({});

	useEffect(() => {
		const v = {};
		scaleDefs.forEach(d => { v[d.key] = Math.round((scales[d.key] || 0) * 100); });
		setVals(v);
	}, [scales]);

	function commit() {
		const out = { ...scales };
		scaleDefs.forEach(d => { out[d.key] = vals[d.key] / 100; });
		onCommit(out);
	}

	return (
		<div>
			<h4 className="scaling-info">
				{t("Heading.Scaling")}
				<span className="tooltip-container" title={t("Message.SelectEnableScaling")}>
					<span className="icon-moreinfo-16x16" />
				</span>
			</h4>
			{loaded && !enabled && <div className="message-banner">{t("Message.SelectEnableScaling")}</div>}
			<div className="section-sliders">
				{scaleDefs.map(d => {
					const r = (rules && rules[d.key]) || { min: 0, max: 1, increment: 0.01 };
					const min = Math.round(r.min * 100), max = Math.round(r.max * 100);
					const v = vals[d.key] == null ? min : vals[d.key];
					const pr = max > min ? Math.round((v - min) / (max - min) * 25) * 4 : 0; // round:4, classes step by 4
					return (
						<div key={d.key} className={"scale-container" + (loaded ? "" : " invisible")}>
							<div className="text-label font-subheader-1">{t(d.label)}</div>
							<div className="scale-label font-body">{v}%</div>
							<input
								type="range"
								id={d.key + "-scale"}
								className={"pr" + pr}
								disabled={!enabled}
								min={min}
								max={max}
								step={Math.max(1, Math.round(r.increment * 100))}
								value={v}
								onChange={e => setVals({ ...vals, [d.key]: Number(e.target.value) })}
								onMouseUp={commit}
								onTouchEnd={commit}
								onKeyUp={commit}
							/>
						</div>
					);
				})}
			</div>
		</div>
	);
}
