import React, { useState } from "react";

import "../../styles/pages/rollercoaster";
import "../../styles/base/footer.css";
import "../../styles/global.css";

import RollercoasterFooter from "../../components/layout/rollercoasterFooter";

import { T } from "../../i18n";
import { signupYears } from "./age";
export default function AvatarSignup() {
    const [selectedAvatar, setSelectedAvatar] = useState(3);

    const [birthday, setBirthday] = useState({
        month: "",
        day: "",
        year: ""
    });

    const [username, setUsername] = useState("");
    const [password, setPassword] = useState("");
    const [gender, setGender] = useState(null);
    const [showPassword, setShowPassword] = useState(false);
    const [submitting, setSubmitting] = useState(false);

    const avatars = [
        "neo-m_neo-m_zipup-jacket_darkOrange_body",
        "neo-f_neo-f_purple-top_lightOrange_body",
        "classic-m_classic-m_roblox-shirt_pastelOrange_body",
        "classic-f_classic-f_denim-white_nougat_body",
        "rthro-m_rthro-m_rbx-green_nougat_body",
        "rthro-f_rthro-f_rbx-black_lightOrange_body",
        "style-m_style-m_guitar-tee_pastelOrange_body",
        "style-f_style-f_denim-jacket_lightOrange_body"
    ];

    const months = [
        ["Jan", "January"],
        ["Feb", "February"],
        ["Mar", "March"],
        ["Apr", "April"],
        ["May", "May"],
        ["Jun", "June"],
        ["Jul", "July"],
        ["Aug", "August"],
        ["Sep", "September"],
        ["Oct", "October"],
        ["Nov", "November"],
        ["Dec", "December"]
    ];

    const days = Array.from(
        { length: 31 },
        (_, i) => String(i + 1).padStart(2, "0")
    );

    const years = signupYears();

    const handleBirthdayChange = (field, value) => {
        setBirthday(prev => ({
            ...prev,
            [field]: value
        }));
    };

    const handleSubmit = async () => {
        setSubmitting(true);

        try {
            console.log({
                avatar: selectedAvatar,
                birthday,
                username,
                password,
                gender
            });
        } finally {
            setSubmitting(false);
        }
    };

    return (
        <>
            <div
                id="landing-page-container"
                className="dark-theme"
            >
                <div className="avatar-signup-container">
                    <div id="action-bar-container">
                        <div id="action-bar">
                            <div className="avatar-text-logo" />

                            <div className="avatar-login-container">
                                <span className="avatar-login-text">
                                    {T("Authentication.SignUp:Label.AlreadyHaveRobloxAccount")}
                                </span>

                                <a
                                    id="main-login-button"
                                    className="btn-control-md avatar-login-button"
                                    href="/login"
                                >
                                    {T("Authentication.Login:Action.LogInCapitalized")}
                                </a>
                            </div>
                        </div>
                    </div>

                    <div
                        className="avatar-content-container avatar-3d-background"
                        id="AvatarContentContainer"
                    >
                        <div>
                            <div className="avatar-title-text">
                                <h1>{T("Authentication.SignUp:Heading.SelectStartingAvatar")}</h1>
                                <p>{T("Authentication.SignUp:Description.ChangeLater")}</p>
                            </div>

                            <div className="avatar-body-container">
                                <ul className="avatar-body-box">
                                    {avatars.map((avatar, index) => (
                                        <div
                                            key={avatar}
                                            className={`avatar-with-shadow ${
                                                selectedAvatar === index
                                                    ? "selected"
                                                    : ""
                                            }`}
                                            onClick={() =>
                                                setSelectedAvatar(index)
                                            }
                                        >
                                            <li
                                                className={`avatar-body-image ${avatar}`}
                                            />

                                            <li
                                                id="avatar-shadow"
                                                className={`avatar-body-image ${avatar}`}
                                            />
                                        </div>
                                    ))}
                                </ul>
                            </div>
                        </div>

                        <div
                            className="avatar-accessory-container"
                            style={{ display: "none" }}
                        >
                            <div className="avatar-thumbnail-container">
                                <div className="avatar-title-text">
                                    <h1>{T("Authentication.SignUp:Heading.CustomizeYourCharacter")}</h1>
                                    <p>{T("Authentication.SignUp:Description.ChangeLater")}</p>
                                </div>

                                <div className="avatar-accessory-image-container">
                                    <div className="avatar-picked-with-shadow">
                                        <div
                                            className="avatar-accessory-image-thumbnail"
                                            style={{
                                                backgroundImage:
                                                    'url("/images/avatar.png")'
                                            }}
                                        />

                                        <div
                                            id="avatar-picked-shadow"
                                            className="avatar-accessory-image-thumbnail"
                                            style={{
                                                backgroundImage:
                                                    'url("/images/avatar.png")'
                                            }}
                                        />
                                    </div>
                                </div>

                                <div className="avatar-randomize-signup-filler" />
                            </div>

                            <div className="avatar-editor-container">
                                <div className="avatar-editor-title">
                                    <button
                                        type="button"
                                        className="icon-back nav-back-icon"
                                        aria-label={T("CommonUI.Controls:Action.Back")}
                                    />

                                    <span className="avatar-text-title">
                                        {T("Authentication.Login:Action.SignUp")}
                                    </span>
                                </div>

                                <div className="avatar-editor-picker">
                                    <div className="dark-theme avatar-signup-form-container">
                                        <div id="signup">
                                            <h3 className="text-center signup-header">
                                                {T("Authentication.SignUp:Heading.SignupHaveFun")}
                                            </h3>

                                            <div className="signup-or-log-in new-username-pwd-rule">
                                                <div className="signup-container">
                                                    <div className="signup-input-area">
                                                        <div className="birthday-container">
                                                            <div className="form-group">
                                                                <label className="birthday-label">
                                                                    {T("Authentication.SignUp:Label.Birthday")}
                                                                </label>

                                                                <div className="form-control birthday-select-group">
                                                                    <div className="rbx-select-group month">
                                                                        <select
                                                                            className="input-field rbx-select"
                                                                            id="MonthDropdown"
                                                                            value={birthday.month}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "month",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Month")}
                                                                            </option>

                                                                            {months.map(
                                                                                ([value, label]) => (
                                                                                    <option
                                                                                        key={value}
                                                                                        value={value}
                                                                                    >
                                                                                        {label}
                                                                                    </option>
                                                                                )
                                                                            )}
                                                                        </select>
                                                                    </div>

                                                                    <div className="rbx-select-group day">
                                                                        <select
                                                                            className="input-field rbx-select"
                                                                            id="DayDropdown"
                                                                            value={birthday.day}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "day",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Day")}
                                                                            </option>

                                                                            {days.map(day => (
                                                                                <option
                                                                                    key={day}
                                                                                    value={day}
                                                                                >
                                                                                    {day}
                                                                                </option>
                                                                            ))}
                                                                        </select>
                                                                    </div>

                                                                    <div className="rbx-select-group year">
                                                                        <select
                                                                            className="input-field rbx-select"
                                                                            id="YearDropdown"
                                                                            value={birthday.year}
                                                                            onChange={e =>
                                                                                handleBirthdayChange(
                                                                                    "year",
                                                                                    e.target.value
                                                                                )
                                                                            }
                                                                            disabled={
                                                                                submitting
                                                                            }
                                                                        >
                                                                            <option
                                                                                value=""
                                                                                disabled
                                                                            >
                                                                                {T("CommonUI.Controls:Label.Year")}
                                                                            </option>

                                                                            {years.map(year => (
                                                                                <option
                                                                                    key={year}
                                                                                    value={year}
                                                                                >
                                                                                    {year}
                                                                                </option>
                                                                            ))}
                                                                        </select>
                                                                    </div>
                                                                </div>

                                                                <p
                                                                    id="signup-BirthdayInputValidation"
                                                                    className="form-control-label font-caption-body input-validation text-error"
                                                                />
                                                            </div>
                                                        </div>

                                                        <div className="form-group">
                                                            <label className="birthday-label">
                                                                {T("Authentication.Login:Label.Username")}
                                                            </label>

                                                            <input
                                                                id="signup-username"
                                                                className="form-control input-field"
                                                                type="text"
                                                                autoComplete="signup-username"
                                                                tabIndex="1"
                                                                placeholder={T("Authentication.Login:Label.Username")}
                                                                value={username}
                                                                onChange={e =>
                                                                    setUsername(
                                                                        e.target.value
                                                                    )
                                                                }
                                                                disabled={
                                                                    submitting
                                                                }
                                                            />

                                                            <p
                                                                id="signup-usernameInputValidation"
                                                                className={`form-control-label font-caption-body input-validation ${
                                                                    username
                                                                        ? "text-error"
                                                                        : "text-info"
                                                                }`}
                                                            >
                                                                {T("Authentication.SignUp:Message.Username.NoRealNameUse")}
                                                            </p>
                                                        </div>

                                                        <div className="form-group password-form-group">
                                                            <label className="birthday-label">
                                                                {T("Authentication.Login:Label.Password")}
                                                            </label>

                                                            <input
                                                                id="signup-password"
                                                                className="form-control input-field password-with-visibility-toggle"
                                                                type={
                                                                    showPassword
                                                                        ? "text"
                                                                        : "password"
                                                                }
                                                                autoComplete="new-password"
                                                                tabIndex="2"
                                                                placeholder={T("Authentication.Login:Label.Password")}
                                                                value={password}
                                                                onChange={e =>
                                                                    setPassword(
                                                                        e.target.value
                                                                    )
                                                                }
                                                                disabled={
                                                                    submitting
                                                                }
                                                            />

                                                            {password && (
                                                                <div
                                                                    className={`icon-password-show password-visibility-toggle ${
                                                                        showPassword
                                                                            ? "icon-password-hide"
                                                                            : "icon-password-show"
                                                                    }`}
                                                                    onClick={() =>
                                                                        setShowPassword(
                                                                            prev =>
                                                                                !prev
                                                                        )
                                                                    }
                                                                />
                                                            )}

                                                            <p
                                                                id="signup-passwordInputValidation"
                                                                className={`form-control-label font-caption-body input-validation ${
                                                                    password
                                                                        ? "text-error"
                                                                        : "text-info"
                                                                }`}
                                                            />
                                                        </div>

                                                        <div className="gender-container">
                                                            <label>
                                                                {T("Authentication.SignUp:Label.Gender")}
                                                            </label>

                                                            <div className="form-group">
                                                                <div className="form-control fake-input-lg">
                                                                    <div
                                                                        id="FemaleButton"
                                                                        className="gender-button text-lead"
                                                                        tabIndex="7"
                                                                        role="button"
                                                                        title={T("Authentication.SignUp:Label.Female")}
                                                                        onClick={() =>
                                                                            setGender(
                                                                                "female"
                                                                            )
                                                                        }
                                                                        onKeyDown={e => {
                                                                            if (
                                                                                e.key ===
                                                                                    "Enter" ||
                                                                                e.key ===
                                                                                    " "
                                                                            ) {
                                                                                e.preventDefault();
                                                                                setGender(
                                                                                    "female"
                                                                                );
                                                                            }
                                                                        }}
                                                                    >
                                                                        <div
                                                                            className={`gender-icon gender-female ${
                                                                                gender ===
                                                                                "female"
                                                                                    ? "gender-selected"
                                                                                    : ""
                                                                            }`}
                                                                        />
                                                                    </div>

                                                                    <div
                                                                        id="MaleButton"
                                                                        className="gender-button text-lead"
                                                                        tabIndex="8"
                                                                        role="button"
                                                                        title={T("Authentication.SignUp:Label.Male")}
                                                                        onClick={() =>
                                                                            setGender(
                                                                                "male"
                                                                            )
                                                                        }
                                                                        onKeyDown={e => {
                                                                            if (
                                                                                e.key ===
                                                                                    "Enter" ||
                                                                                e.key ===
                                                                                    " "
                                                                            ) {
                                                                                e.preventDefault();
                                                                                setGender(
                                                                                    "male"
                                                                                );
                                                                            }
                                                                        }}
                                                                    >
                                                                        <div
                                                                            className={`gender-icon gender-male ${
                                                                                gender ===
                                                                                "male"
                                                                                    ? "gender-selected"
                                                                                    : ""
                                                                            }`}
                                                                        />
                                                                    </div>
                                                                </div>

                                                                <p
                                                                    id="signup-GenderInputValidation"
                                                                    className="form-control-label font-caption-body input-validation text-error"
                                                                />
                                                            </div>
                                                        </div>

                                                        <div className="legal-text-container">
                                                            <div className="terms-agreement">
                                                                {T("Rophix.Signup:Label.ByClicking")}{" "}
                                                                <span>
                                                                    {T("Authentication.Login:Action.SignUpCapitalized")}
                                                                </span>
                                                                {T("Rophix.Signup:Label.YouAreAgreeingToThe")}{" "}
                                                                <a href="/info/terms">
                                                                    {T("Feature.IdVerification:Description.TermsOfUse")}
                                                                </a>{" "}
                                                                {T("Rophix.Signup:Label.AndAcknowledgingThe")}{" "}
                                                                <a href="/info/privacy">
                                                                    {T("Feature.IdVerification:Description.PrivacyPolicy")}
                                                                </a>
                                                            </div>
                                                        </div>

                                                        <div className="captcha-container">
                                                            <div
                                                                id="captchaV2-1"
                                                                className="captchav2-funcaptcha-modal-body"
                                                            />
                                                        </div>

                                                        <button
                                                            id="signup-button"
                                                            type="button"
                                                            tabIndex="10"
                                                            className="btn-primary-md signup-submit-button"
                                                            disabled={submitting}
                                                            onClick={handleSubmit}
                                                        >
                                                            {T("Authentication.Login:Action.SignUpCapitalized")}
                                                        </button>

                                                        <noscript>
                                                            <div className="text-danger">
                                                                <strong>
                                                                    {T("Rophix.Signup:Label.JavaScriptIsRequired")}
                                                                </strong>
                                                            </div>
                                                        </noscript>

                                                        <div
                                                            id="GeneralErrorText"
                                                            className="input-validation-large alert-warning font-bold"
                                                            style={{
                                                                display: "none"
                                                            }}
                                                        />
                                                    </div>
                                                </div>
                                            </div>
                                        </div>
                                    </div>
                                </div>
                            </div>
                        </div>
                    </div>
                </div>
            </div>

            <RollercoasterFooter />
        </>
    );
}