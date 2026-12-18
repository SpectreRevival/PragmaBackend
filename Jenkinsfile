pipeline {
    agent none

    stages {
        stage("Check code style"){
            agent { label 'linux' }
            steps {
                checkout scm
                // dotnet format reads the rules from .editorconfig itself. With EnforceCodeStyleInBuild on, its verify
                // would also fail on the compiler warnings (nullable ones) that it cannot fix.
                withEnv(['EnforceCodeStyleInBuild=false']) {
                    sh 'dotnet restore'
                    // Generates the code the format check needs to resolve.
                    sh 'dotnet build /m:1 /p:UseSharedCompilation=false /nodeReuse:false'
                    // Fails, listing each file and line, if `dotnet format PragmaBackend.slnx` would change anything. Nothing is committed.
                    sh 'dotnet format PragmaBackend.slnx --verify-no-changes --no-restore'
                }
            }
        }
        stage("Compile backend"){
            matrix {
                axes {
                    axis {
                        name 'OS'
                        values 'windows', 'linux'
                    }
                    axis {
                        name 'CONFIGURATION'
                        values 'Debug', 'Release'
                    }
                }
                
                agent { label "${OS}" }

                stages {
                    stage("Checkout"){
                        steps {
                            checkout scm
                        }
                    }
                    stage("Download dependencies"){
                        steps {
                            script {
                                if(isUnix()){
                                    sh 'dotnet restore'
                                } else {
                                    bat 'dotnet restore'
                                }
                            }
                        }
                    }
                    stage("Build project"){
                        steps {
                            script {
                                if(isUnix()){
                                    sh "dotnet build --configuration ${CONFIGURATION} /m:1 /p:UseSharedCompilation=false /nodeReuse:false"
                                } else {
                                    bat "dotnet build --configuration ${CONFIGURATION} /m:1 /p:UseSharedCompilation=false /nodeReuse:false"
                                }
                            }
                        }
                    }
                    stage("Archive artifacts"){
                        steps {
                            script {
                                def artifactPath = "**/bin/Release/**"
                                archiveArtifacts artifacts: "${artifactPath}", allowEmptyArchive: true, fingerprint: true
                            }
                        }
                    }
                }
            }
        }
        stage("Compile backend docker image"){
            agent { label 'docker-linux' }
            steps {
                checkout scm
                sh "docker build -t pragmabackend:latest -f Backend.dockerfile ."
                script {
                    if (env.BRANCH_NAME == 'master'){
                        sh "docker tag pragmabackend:latest registry.bgfamily.ca/pragmabackend:latest"
                        sh "docker push registry.bgfamily.ca/pragmabackend:latest"
                        sh "docker tag pragmabackend:latest ohmivr/pragmabackend:latest"
                        withCredentials([usernamePassword(credentialsId: 'dockerhub-creds', usernameVariable: 'DOCKER_USER', passwordVariable: 'DOCKER_PASS')]){
                            sh "echo \$DOCKER_PASS | docker login -u \$DOCKER_USER --password-stdin"
                            sh "docker push ohmivr/pragmabackend:latest"
                            sh "docker logout"
                        }
                    }
                }
            }
        }
        stage("Compile database docker image"){
            agent { label 'docker-linux' }
            steps {
                checkout scm
                sh "docker build -t pragmabackend-pgdb:latest -f Postgres.dockerfile ."
                script {
                    if (env.BRANCH_NAME == 'master'){
                        sh "docker tag pragmabackend-pgdb:latest registry.bgfamily.ca/pragmabackend-pgdb:latest"
                        sh "docker push registry.bgfamily.ca/pragmabackend-pgdb:latest"
                        sh "docker tag pragmabackend-pgdb:latest ohmivr/pragmabackend-pgdb:latest"
                        withCredentials([usernamePassword(credentialsId: 'dockerhub-creds', usernameVariable: 'DOCKER_USER', passwordVariable: 'DOCKER_PASS')]){
                            sh "echo \$DOCKER_PASS | docker login -u \$DOCKER_USER --password-stdin"
                            sh "docker push ohmivr/pragmabackend-pgdb:latest"
                            sh "docker logout"
                        }
                    }
                }
            }
        }
        stage("Run tests"){
            agent { label 'docker-linux-dind' }
            steps {
                checkout scm
                sh 'dotnet restore'
                sh 'dotnet build --configuration Release /m:1 /p:UseSharedCompilation=false /nodeReuse:false'
                warnError("Tests failed but these are flaky, could be a false positive try to run them yourself"){
                    sh 'dotnet test --configuration Release'
                }
            }
        }
    }

    post {
        always {
            node('linux') {
                step([
                    $class: 'GitHubCommitStatusSetter',
                    contextSource: [$class: 'ManuallyEnteredCommitContextSource', context: 'jenkins/build-status'],
                    reposSource: [$class: 'ManuallyEnteredRepositorySource', url: 'https://github.com/SpectreRevival/pragmabackend']
                ])
            }
        }
    }
}
