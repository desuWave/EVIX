# Micro System

Micro System is a development philosophy concerned with
the rational use of limited computational resources.

Its implementation principles include:

1. Minimize unnecessary source-code and artifact growth.
2. Preserve functionality required by practical use cases.
3. Reuse qualified components before introducing new ones.
4. Avoid unnecessary project and dependency proliferation.
5. Measure implementation size and execution behavior.
6. Qualify changes through reproducible experiments.
7. Preserve evidence of successful and unsuccessful tests.

Small implementations are not considered sufficient
merely because they are small.

Practical functionality, correctness and maintainability
remain essential evaluation criteria.

EVIX currently uses one tracked C# project file.

## IO-989

Preserve a qualified reference, isolate a candidate, measure practical improvements and regression behavior, reject demonstrated regressions and accept within the verified scope. Retain backups until sufficient qualification.

| Component | Prior 007F9 | Accepted 007F9 |
|---|---:|---:|
| Managed core | 281,088 B | 283,648 B |
| Native CLR host | 18,432 B | 18,432 B |
| Native PTY | 18,328 B | 18,328 B |
| APK | 9,320,736 B | 9,320,736 B |

EVS adds qualified functionality with zero final APK growth. This does not imply arbitrary future features will have zero size cost.
