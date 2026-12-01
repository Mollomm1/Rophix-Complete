import React from 'react';
import '../../../styles/pages/error';
import NotFoundImage from '../../../assets/images/NotFound.png';

import { T } from "../../../i18n";
export default function NotFound() { // omg entity 404
    return (
        <div className="request-error-page-content">
            <div className="default-error-page">
                <div className="message-container">
                    <h3 className="error-title">
                        {T("CommonUI.Messages:Response.PageNotFoundDescrition")}
                    </h3>

                    <h4 className="error-message">
                        404 <span>|</span> {T("CommonUI.Messages:Response.PageNotFound")}
                    </h4>
                </div>

                <img
                    src={NotFoundImage}
                    className="error-image"
                    alt={T("Feature.Chat:Message.Error")}
                />

                <div className="action-buttons">
                    <a
                        className="btn-primary-md btn-min-width"
                        href="#"
                        title={T("CommonUI.Messages:Action.PreviousPage")}
                        onClick={(e) => {
                            e.preventDefault();
                            window.history.back();
                        }}
                    >
                        {T("CommonUI.Controls:Action.Back")}
                    </a>

                    <a
                        className="btn-control-md btn-min-width"
                        href="/"
                        title={T("CommonUI.Messages:Action.ReturnHome")}
                    >
                        {T("CommonUI.Features:Label.sHome")}
                    </a>
                </div>
            </div>
        </div>
    );
}