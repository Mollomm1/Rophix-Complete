import React, { useState } from "react";
import Modal from "../../../../../components/common/modal";
import { t, bodyParts } from "../../constants";

function Dots({ palette, isActive, onPick, small }) {
	return (
		<div className={small ? "bodycolors-list-sm" : "bodycolors-list"}>
			{palette.map(c => (
				<div
					key={c.brickColorId}
					title={c.name}
					className={"color-dot" + (isActive(c) ? " active" : "")}
					style={{ backgroundColor: c.hexColor }}
					onClick={() => onPick(c)}
				/>
			))}
		</div>
	);
}

export default function BodyColors({ palette, advancedPalette, colors, onChange }) {
	const [advanced, setAdvanced] = useState(false);
	const [part, setPart] = useState("headColorId");
	const ids = bodyParts.map(p => colors[p.key]);
	const uniform = ids.every(id => id === ids[0]);

	function pickAll(c) {
		const next = {};
		bodyParts.forEach(p => { next[p.key] = c.brickColorId; });
		onChange(next);
	}

	function pickPart(c) {
		onChange({ ...colors, [part]: c.brickColorId });
	}

	return (
		<div className="section-content">
			<Dots palette={palette} isActive={c => uniform && c.brickColorId === ids[0]} onPick={pickAll} />
			<a className="text-link advanced-link" onClick={() => setAdvanced(true)}>{t("Action.Advanced")}</a>

			{advanced && (
				<Modal
					title={t("Heading.SkinToneBodyParts")}
					className="advanced-modal"
					contentId="advanced-body-colors"
					onClose={() => setAdvanced(false)}
					footer={<button type="button" className="btn-control-md btn-min-width" onClick={() => setAdvanced(false)}>{t("Action.Done")}</button>}
				>
					<div className="bodycolors-radio-list">
						{bodyParts.map(p => (
							<div key={p.key} className="radio">
								<input type="radio" name="radio1" id={"radio-" + p.key} checked={part === p.key} onChange={() => setPart(p.key)} />
								<label htmlFor={"radio-" + p.key}>{t(p.label)}</label>
							</div>
						))}
					</div>
					<Dots small palette={advancedPalette || palette} isActive={c => c.brickColorId === colors[part]} onPick={pickPart} />
				</Modal>
			)}
		</div>
	);
}
