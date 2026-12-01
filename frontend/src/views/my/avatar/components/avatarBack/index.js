import React from "react";
import Thumb from "../../../../../components/common/thumb";
import Thumb3d, { use3dPref, webglOk } from "../../../../../components/common/thumb/three";
import { t } from "../../constants";

import { T } from "../../../../../i18n";
export default function AvatarBack({ userId, version, avatarType, onTypeChange, typeBusy, hatSlots, showHatSlots, onHatSlotClick, loaded }) {
	const [pref, setPref] = use3dPref();
	const [gl] = React.useState(webglOk);
	const is3d = gl && pref;
	return (
		<div className="avatar-back">
			<div className={"avatar-type-toggle pill-toggle" + (loaded ? "" : " invisible")} title={t("Label.SwitchAvatarType")}>
				{["R6", "R15"].map(type => (
					<React.Fragment key={type}>
						<input
							type="radio"
							id={"radio-" + type}
							value={type}
							checked={avatarType === type}
							disabled={typeBusy}
							onChange={() => onTypeChange(type)}
						/>
						<label htmlFor={"radio-" + type}>{type}</label>
					</React.Fragment>
				))}
			</div>

			{showHatSlots && (
				<div className="hat-slots">
					{hatSlots.map((slot, i) => (
						<div key={i} className="hat-slot">
							{!slot.empty && (
								<span className="thumbnail-2d-container" onClick={() => onHatSlotClick(slot)}>
									<Thumb kind="asset" id={slot.id} size="110x110" alt="" />
								</span>
							)}
						</div>
					))}
				</div>
			)}

			<div className={"avatar-thumbnail" + (showHatSlots ? " slots-visible" : "")}>
				<div id="UserAvatar" className={"thumbnail-holder delayed-thumbnail-holder" + (gl ? " 3d-thumbs-enabled" : "")}>
					{userId && is3d && <Thumb3d kind="avatar" id={userId} version={version} elementId="thumbnail-3d-container" />}
					{userId && !is3d && (
						<span className="thumbnail-2d-container">
							<Thumb
								kind="avatar"
								id={userId}
								size="352x352"
								alt={T("Rophix.Home:Label.Avatar")}
								version={version}
								placeholder={<div className="thumbnail-loader"><span className="spinner spinner-default" /></div>}
							/>
						</span>
					)}
					{/* 2021: toggle-three-dee shows the mode you'd switch to */}
					{gl && userId && <span className="toggle-three-dee btn-control btn-control-small" onClick={() => setPref(!is3d)}>{is3d ? "2D" : "3D"}</span>}
				</div>
				{/* 2021 default clothing notice, fades out on its own */}
			</div>
		</div>
	);
}
