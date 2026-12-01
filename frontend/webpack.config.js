const fs = require("fs");
const path = require("path");

const HtmlWebpackPlugin = require("html-webpack-plugin");
const MiniCssExtractPlugin = require("mini-css-extract-plugin");
const CopyWebpackPlugin = require("copy-webpack-plugin");
const CssMinimizerPlugin = require("css-minimizer-webpack-plugin");
const CompressionPlugin = require("compression-webpack-plugin");
const zlib = require("zlib");

const prod = process.argv.indexOf("production") !== -1 || process.env.NODE_ENV === "production";

const paths = [
    path.resolve(__dirname, "../Roblox/src/services/Roblox.Web/webpack"),
    path.resolve(__dirname, "../rophix-project/Roblox/src/services/Roblox.Web/webpack")
];

const outputPath =
    paths.find(p => fs.existsSync(path.dirname(p))) ||
    path.resolve(__dirname, "./dist");

const publicPath = path.resolve(__dirname, "./src/public");

module.exports = {
    mode: "development",

    // make webpack runtime ES5 too
    target: ["web", "es5"],

    entry: {
        Main: "./src/index.js"
    },

    output: {
        path: outputPath,

        filename: "[contenthash].js",
        chunkFilename: "[name].[contenthash].js",

        publicPath: "/",

        clean: true,

        environment: {
            arrowFunction: false,
            const: false,
            destructuring: false,
            forOf: false,
            module: false,
            optionalChaining: false,
            templateLiteral: false
        }
    },

    module: {
        rules: [
            {
                test: /\.m?jsx?$/,

                exclude: /node_modules[\\/](core-js|core-js-pure|regenerator-runtime|webpack|@babel[\\/]runtime)[\\/]/,

                use: {
                    loader: "babel-loader",
                    options: {
                        sourceType: "unambiguous"
                    }
                }
            },

            {
                test: /\.css$/,

                use: [
                    MiniCssExtractPlugin.loader,
                    "css-loader"
                ]
            },

            {
                test: /\.(png|jpe?g|gif|svg|webp)$/i,

                type: "asset/resource",

                generator: {
                    filename: "images/[name].[contenthash][ext]"
                }
            },

            {
                test: /\.(woff2?|ttf|eot)$/i,

                type: "asset/resource",

                generator: {
                    filename: "fonts/[name].[contenthash][ext]"
                }
            }
        ]
    },

    resolve: {
        extensions: [".js", ".jsx", ".css"],
        mainFiles: ["index"]
    },

    plugins: [
        ...(prod ? [
            new CompressionPlugin({
                filename: "[path][base].br",
                algorithm: "brotliCompress",
                test: /\.(js|css|html|svg|json)$/,
                compressionOptions: { params: { [zlib.constants.BROTLI_PARAM_QUALITY]: 11 } },
                threshold: 1024,
                minRatio: 0.9
            }),
            new CompressionPlugin({
                filename: "[path][base].gz",
                algorithm: "gzip",
                test: /\.(js|css|html|svg|json)$/,
                compressionOptions: { level: 9 },
                threshold: 1024,
                minRatio: 0.9
            })
        ] : []),

        new MiniCssExtractPlugin({
            filename: "[contenthash].css",
            chunkFilename: "[name].[contenthash].css"
        }),

        new HtmlWebpackPlugin({
            template: path.join(publicPath, "index.html"),
            chunks: ["Main"]
        }),

        new CopyWebpackPlugin({
            patterns: [
                {
                    from: publicPath,
                    to: ".",

                    globOptions: {
                        ignore: [
                            "**/index.html"
                        ]
                    }
                }
            ]
        })
    ],

    devServer: {
        port: 4200,
        hot: true,
        historyApiFallback: true,

        client: {
            overlay: true
        }
    },

    devtool: prod ? false : "source-map",

    optimization: {
        splitChunks: {
            chunks: "all"
        },
        minimizer: ["...", new CssMinimizerPlugin()]
    },

    performance: {
        maxAssetSize: 500 * 1024,
        maxEntrypointSize: 500 * 1024
    }
};